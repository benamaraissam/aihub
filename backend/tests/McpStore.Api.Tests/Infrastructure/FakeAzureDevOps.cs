using System.Collections.Concurrent;
using System.Text;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>In-memory Azure DevOps: organization <c>contoso</c>, project <c>Platform</c>, repositories created by tests.</summary>
public sealed class FakeAzureDevOps : IAzureDevOpsClient
{
    public const string Organization = "contoso";
    public const string Project = "Platform";
    public const string ValidPat = "good-pat";

    private readonly ConcurrentDictionary<string, FakeRepo> _repos = new(StringComparer.Ordinal);

    public sealed class FakeRepo(string id, string name)
    {
        public string Id { get; } = id;

        public string Name { get; } = name;

        public ConcurrentDictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        public string Commit { get; private set; } = Guid.NewGuid().ToString("N");

        public string Message { get; private set; } = "Initial commit";

        public void Set(string path, string content) => Files[path] = Encoding.UTF8.GetBytes(content);

        public void Push(string message)
        {
            Commit = Guid.NewGuid().ToString("N");
            Message = message;
        }
    }

    public FakeRepo CreateRepo(string name)
    {
        var repo = new FakeRepo(Guid.NewGuid().ToString(), name);
        _repos[repo.Id] = repo;
        return repo;
    }

    private static void Check(DevOpsAuth auth)
    {
        if (auth != DevOpsAuth.Pat(ValidPat))
        {
            throw new ConflictException("Azure DevOps refused the credentials");
        }
    }

    private FakeRepo Repo(DevOpsAuth auth, string organization, string project, string repositoryId)
    {
        Check(auth);
        return organization == Organization && project == Project && _repos.TryGetValue(repositoryId, out var repo) ? repo : throw new NotFoundException("Not found in Azure DevOps");
    }

    public Task<DevOpsProfile> ProfileAsync(DevOpsAuth auth, CancellationToken cancellationToken)
    {
        Check(auth);
        return Task.FromResult(new DevOpsProfile("member-1", "Test User"));
    }

    public Task<IReadOnlyList<string>> OrganizationsAsync(DevOpsAuth auth, string memberId, CancellationToken cancellationToken)
    {
        Check(auth);
        return Task.FromResult<IReadOnlyList<string>>([Organization]);
    }

    public Task<IReadOnlyList<DevOpsProject>> ProjectsAsync(DevOpsAuth auth, string organization, CancellationToken cancellationToken)
    {
        Check(auth);
        return organization == Organization
            ? Task.FromResult<IReadOnlyList<DevOpsProject>>([new DevOpsProject("p1", Project)])
            : throw new NotFoundException("Not found in Azure DevOps");
    }

    public Task<IReadOnlyList<DevOpsRepository>> RepositoriesAsync(DevOpsAuth auth, string organization, string project, CancellationToken cancellationToken)
    {
        Check(auth);
        return Task.FromResult<IReadOnlyList<DevOpsRepository>>([.. _repos.Values.Select(r => new DevOpsRepository(r.Id, r.Name, "main", $"https://dev.azure.com/{Organization}/{Project}/_git/{r.Name}"))]);
    }

    public Task<IReadOnlyList<string>> BranchesAsync(DevOpsAuth auth, string organization, string project, string repositoryId, CancellationToken cancellationToken)
    {
        Repo(auth, organization, project, repositoryId);
        return Task.FromResult<IReadOnlyList<string>>(["main"]);
    }

    public Task<IReadOnlyList<string>> FilePathsAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string branch, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([.. Repo(auth, organization, project, repositoryId).Files.Keys]);

    public Task<DevOpsCommit?> LatestCommitAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string branch, string path, CancellationToken cancellationToken)
    {
        var repo = Repo(auth, organization, project, repositoryId);
        return Task.FromResult<DevOpsCommit?>(repo.Files.Keys.Any(k => k.StartsWith(path + "/", StringComparison.Ordinal)) ? new DevOpsCommit(repo.Commit, repo.Message) : null);
    }

    public Task<byte[]> FileAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string path, string branch, CancellationToken cancellationToken) =>
        Task.FromResult(Repo(auth, organization, project, repositoryId).Files.TryGetValue(path, out var bytes) ? bytes : throw new NotFoundException("Not found in Azure DevOps"));

    public Task<IReadOnlyDictionary<string, byte[]>> FolderAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string path, string commitId, int maxTotalBytes, CancellationToken cancellationToken)
    {
        var prefix = path.TrimEnd('/') + "/";
        return Task.FromResult<IReadOnlyDictionary<string, byte[]>>(Repo(auth, organization, project, repositoryId).Files
            .Where(f => f.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(f => f.Key[prefix.Length..], f => f.Value, StringComparer.Ordinal));
    }
}
