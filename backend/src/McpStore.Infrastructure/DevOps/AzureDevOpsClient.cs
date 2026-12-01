using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Infrastructure.DevOps;

/// <summary>Azure DevOps Services REST API 7.1 (profiles, accounts, projects, git).</summary>
public sealed partial class AzureDevOpsClient(IHttpClientFactory httpFactory, IOptions<AzureDevOpsOptions> options, ILogger<AzureDevOpsClient> logger) : IAzureDevOpsClient
{
    public const string HttpClientName = "azure-devops";
    private const string Api = "api-version=7.1";
    private const int MaxFolderFiles = 200;

    private string BaseUrl => options.Value.BaseUrl.TrimEnd('/');

    public async Task<DevOpsProfile> ProfileAsync(DevOpsAuth auth, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync(auth, $"{options.Value.ProfileUrl.TrimEnd('/')}/_apis/profile/profiles/me?{Api}", cancellationToken);
        return new DevOpsProfile(json["id"]?.ToString() ?? string.Empty, json["displayName"]?.ToString() ?? json["emailAddress"]?.ToString() ?? "Azure DevOps");
    }

    public async Task<IReadOnlyList<string>> OrganizationsAsync(DevOpsAuth auth, string memberId, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync(auth, $"{options.Value.ProfileUrl.TrimEnd('/')}/_apis/accounts?memberId={Uri.EscapeDataString(memberId)}&{Api}", cancellationToken);
        return [.. Values(json).Select(v => v["accountName"]?.ToString()).OfType<string>().Order(StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<IReadOnlyList<DevOpsProject>> ProjectsAsync(DevOpsAuth auth, string organization, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync(auth, $"{BaseUrl}/{E(organization)}/_apis/projects?$top=500&{Api}", cancellationToken);
        return [.. Values(json).Select(v => new DevOpsProject(v["id"]!.ToString(), v["name"]!.ToString())).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<IReadOnlyList<DevOpsRepository>> RepositoriesAsync(DevOpsAuth auth, string organization, string project, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync(auth, $"{BaseUrl}/{E(organization)}/{E(project)}/_apis/git/repositories?{Api}", cancellationToken);
        return [.. Values(json)
            .Where(v => v["isDisabled"]?.GetValue<bool>() != true)
            .Select(v => new DevOpsRepository(v["id"]!.ToString(), v["name"]!.ToString(), StripHeads(v["defaultBranch"]?.ToString()), v["webUrl"]?.ToString()))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<IReadOnlyList<string>> BranchesAsync(DevOpsAuth auth, string organization, string project, string repositoryId, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync(auth, $"{Repo(organization, project, repositoryId)}/refs?filter=heads/&{Api}", cancellationToken);
        return [.. Values(json).Select(v => StripHeads(v["name"]?.ToString())).OfType<string>().Order(StringComparer.Ordinal)];
    }

    public async Task<IReadOnlyList<string>> FilePathsAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string branch, CancellationToken cancellationToken)
    {
        var json = await GetJsonAsync(auth, $"{Repo(organization, project, repositoryId)}/items?recursionLevel=Full&{Version(branch, "branch")}&{Api}", cancellationToken);
        return [.. Blobs(json)];
    }

    public async Task<DevOpsCommit?> LatestCommitAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string branch, string path, CancellationToken cancellationToken)
    {
        try
        {
            var json = await GetJsonAsync(
                auth,
                $"{Repo(organization, project, repositoryId)}/commits?searchCriteria.itemPath={E(path)}&searchCriteria.itemVersion.version={E(branch)}&searchCriteria.itemVersion.versionType=branch&searchCriteria.$top=1&{Api}",
                cancellationToken);
            return Values(json).Select(v => new DevOpsCommit(v["commitId"]!.ToString(), v["comment"]?.ToString())).FirstOrDefault();
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    public Task<byte[]> FileAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string path, string branch, CancellationToken cancellationToken) =>
        GetBytesAsync(auth, $"{Repo(organization, project, repositoryId)}/items?path={E(path)}&{Version(branch, "branch")}&download=true&$format=octetStream&{Api}", cancellationToken);

    public async Task<IReadOnlyDictionary<string, byte[]>> FolderAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string path, string commitId, int maxTotalBytes, CancellationToken cancellationToken)
    {
        var repo = Repo(organization, project, repositoryId);
        var json = await GetJsonAsync(auth, $"{repo}/items?scopePath={E(path)}&recursionLevel=Full&{Version(commitId, "commit")}&{Api}", cancellationToken);
        var prefix = path == "/" ? "/" : path.TrimEnd('/') + "/";
        var blobs = Blobs(json).Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        if (blobs.Count > MaxFolderFiles)
        {
            throw new ValidationException($"The folder has more than {MaxFolderFiles} files", new Dictionary<string, string[]> { ["path"] = ["Too many files"] });
        }

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        foreach (var blob in blobs)
        {
            var bytes = await GetBytesAsync(auth, $"{repo}/items?path={E(blob)}&{Version(commitId, "commit")}&download=true&$format=octetStream&{Api}", cancellationToken);
            total += bytes.Length;
            if (total > maxTotalBytes)
            {
                throw new ValidationException(
                    $"The skill folder is larger than the {maxTotalBytes / (1024d * 1024):0.#} MB limit (Store:MaxSkillTotalBytes)",
                    new Dictionary<string, string[]> { ["path"] = ["Too large"] });
            }

            files[blob[prefix.Length..]] = bytes;
        }

        return files;
    }

    private string Repo(string organization, string project, string repositoryId) =>
        $"{BaseUrl}/{E(organization)}/{E(project)}/_apis/git/repositories/{E(repositoryId)}";

    private static string Version(string version, string type) =>
        $"versionDescriptor.version={E(version)}&versionDescriptor.versionType={type}";

    private static string E(string value) => Uri.EscapeDataString(value);

    private static string? StripHeads(string? refName) =>
        refName is null ? null : refName.StartsWith("refs/heads/", StringComparison.Ordinal) ? refName["refs/heads/".Length..] : refName;

    private static IEnumerable<JsonNode> Values(JsonNode json) => json["value"] is JsonArray array ? array.OfType<JsonNode>() : [];

    private static IEnumerable<string> Blobs(JsonNode json) =>
        Values(json).Where(v => v["isFolder"]?.GetValue<bool>() != true && v["gitObjectType"]?.ToString() is null or "blob")
            .Select(v => v["path"]?.ToString()).OfType<string>();

    private async Task<JsonNode> GetJsonAsync(DevOpsAuth auth, string url, CancellationToken ct)
    {
        var bytes = await GetBytesAsync(auth, url, ct, json: true);
        try
        {
            return JsonNode.Parse(bytes) ?? new JsonObject();
        }
        catch (System.Text.Json.JsonException)
        {
            throw new UpstreamException("Azure DevOps returned an unexpected response");
        }
    }

    private async Task<byte[]> GetBytesAsync(DevOpsAuth auth, string url, CancellationToken ct, bool json = false)
    {
        var http = httpFactory.CreateClient(HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue(auth.Scheme, auth.Parameter);
        request.Headers.Accept.ParseAdd(json ? "application/json" : "application/octet-stream");
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new UpstreamException($"Azure DevOps could not be reached: {ex.Message}");
        }

        using (response)
        {
            // A rejected PAT gets a 203 with the sign-in page instead of a 401.
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NonAuthoritativeInformation)
            {
                LogRefused(logger, new Uri(url).Host, (int)response.StatusCode);
                throw new ConflictException("Azure DevOps refused the credentials: check the token and its scopes (Code: Read), or connect again");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new ForbiddenException("Your Azure DevOps account has no access to this resource");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                throw new NotFoundException("Not found in Azure DevOps");
            }

            if (!response.IsSuccessStatusCode)
            {
                LogFailed(logger, new Uri(url).Host, (int)response.StatusCode);
                throw new UpstreamException($"Azure DevOps answered {(int)response.StatusCode}");
            }

            return await response.Content.ReadAsByteArrayAsync(ct);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Azure DevOps ({Host}) refused the credentials ({Status})")]
    private static partial void LogRefused(ILogger logger, string host, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Azure DevOps ({Host}) call failed with {Status}")]
    private static partial void LogFailed(ILogger logger, string host, int status);
}
