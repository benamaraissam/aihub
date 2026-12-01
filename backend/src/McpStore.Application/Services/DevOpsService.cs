using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Application.Skills;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using McpStore.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Services;

internal sealed partial class DevOpsService(
    IStoreDbContext db,
    ICurrentUser currentUser,
    ISecretProtector secrets,
    IAzureDevOpsClient client,
    IRemoteConnector connector,
    ISkillService skills,
    IOptions<AzureDevOpsOptions> devOpsOptions,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock) : IDevOpsService, IDevOpsSync
{
    private const int MaxCandidates = 50;
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    private AzureDevOpsOptions Options => devOpsOptions.Value;

    private string RedirectUri => Options.RedirectUri ?? storeOptions.Value.PublicBase + "/api/devops/oauth/callback";

    public async Task<DevOpsStatusDto> StatusAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var connection = await db.DevOpsConnections.AsNoTracking().FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        return new DevOpsStatusDto
        {
            OAuthAvailable = Options.OAuthAvailable,
            Connected = connection is not null,
            Kind = connection?.Kind,
            Organization = connection?.Organization,
            AccountName = connection?.AccountName,
            ExpiresAt = connection?.ExpiresAt,
            RedirectUri = Options.OAuthAvailable ? RedirectUri : null,
        };
    }

    public Task<AuthorizeUrlDto> AuthorizeAsync(string origin, string? returnPath, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        if (!Options.OAuthAvailable)
        {
            throw new ConflictException("Azure DevOps OAuth is not configured on this store: connect with a personal access token");
        }

        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var state = secrets.Protect(new Dictionary<string, string>
        {
            ["kind"] = "devops-oauth",
            ["user"] = userId.ToString(),
            ["verifier"] = verifier,
            ["origin"] = origin.TrimEnd('/'),
            ["return"] = SafePath(returnPath) ?? "/publish/skill?source=devops",
            ["expires"] = clock.GetUtcNow().Add(StateLifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        });
        var query = new Dictionary<string, string>
        {
            ["client_id"] = Options.ClientId!,
            ["response_type"] = "code",
            ["redirect_uri"] = RedirectUri,
            ["response_mode"] = "query",
            ["scope"] = Options.Scope,
            ["state"] = state,
            ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        var qs = string.Join('&', query.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return Task.FromResult(new AuthorizeUrlDto($"{Options.AuthorizeEndpoint}?{qs}"));
    }

    public async Task<string> CompleteAuthorizationAsync(string? code, string state, string? error, CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<string, string> data;
        try
        {
            data = secrets.Unprotect(state);
        }
        catch (CryptographicException)
        {
            throw Invalid("state", "Invalid or tampered state");
        }

        if (data.GetValueOrDefault("kind") != "devops-oauth"
            || !Guid.TryParse(data.GetValueOrDefault("user"), out var userId)
            || !long.TryParse(data.GetValueOrDefault("expires"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expires))
        {
            throw Invalid("state", "Invalid state");
        }

        var back = data["origin"] + data["return"];
        string Back(string key, string value) => back + (back.Contains('?', StringComparison.Ordinal) ? "&" : "?") + key + "=" + Uri.EscapeDataString(value);
        if (error is not null)
        {
            return Back("devops_error", error);
        }

        if (DateTimeOffset.FromUnixTimeSeconds(expires) < clock.GetUtcNow() || string.IsNullOrEmpty(code))
        {
            return Back("devops_error", "The sign-in took too long or was cancelled; try again");
        }

        try
        {
            var tokens = await connector.RequestTokenAsync(
                new Uri(Options.TokenEndpoint),
                new Dictionary<string, string>
                {
                    ["grant_type"] = "authorization_code",
                    ["code"] = code,
                    ["redirect_uri"] = RedirectUri,
                    ["code_verifier"] = data["verifier"],
                    ["scope"] = Options.Scope,
                },
                Options.ClientId,
                Options.ClientSecret,
                cancellationToken);
            var profile = await client.ProfileAsync(DevOpsAuth.Bearer(tokens.AccessToken), cancellationToken);
            var values = new Dictionary<string, string> { ["access_token"] = tokens.AccessToken, ["member_id"] = profile.Id };
            if (tokens.RefreshToken is { Length: > 0 } refresh)
            {
                values["refresh_token"] = refresh;
            }

            await SaveConnectionAsync(userId, DevOpsCredentialKind.OAuth, null, profile.DisplayName, values, tokens.ExpiresAt, cancellationToken);
            return Back("devops", "connected");
        }
        catch (AppException ex)
        {
            return Back("devops_error", ex.Message);
        }
    }

    public async Task<DevOpsStatusDto> SavePatAsync(DevOpsPatRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        var organization = request.Organization.Trim();
        if (!OrganizationRegex().IsMatch(organization))
        {
            throw Invalid("organization", "Enter the organization name (dev.azure.com/<organization>)");
        }

        if (string.IsNullOrWhiteSpace(request.Token) || request.Token.Length > 1024)
        {
            throw Invalid("token", "Enter a personal access token with Code (Read) scope");
        }

        var auth = DevOpsAuth.Pat(request.Token.Trim());
        await client.ProjectsAsync(auth, organization, cancellationToken); // validates the token
        await SaveConnectionAsync(userId, DevOpsCredentialKind.Pat, organization, organization, new Dictionary<string, string> { ["pat"] = request.Token.Trim() }, null, cancellationToken);
        return await StatusAsync(cancellationToken);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var connection = await db.DevOpsConnections.FirstOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        if (connection is not null)
        {
            db.DevOpsConnections.Remove(connection);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<string>> OrganizationsAsync(CancellationToken cancellationToken = default)
    {
        var (connection, auth) = await MyAuthAsync(cancellationToken);
        if (connection.Kind == DevOpsCredentialKind.Pat)
        {
            return [connection.Organization!];
        }

        var memberId = secrets.Unprotect(connection.SecretsProtected).GetValueOrDefault("member_id")
            ?? (await client.ProfileAsync(auth, cancellationToken)).Id;
        return await client.OrganizationsAsync(auth, memberId, cancellationToken);
    }

    public async Task<IReadOnlyList<DevOpsProject>> ProjectsAsync(string organization, CancellationToken cancellationToken = default)
    {
        var (_, auth) = await MyAuthAsync(cancellationToken);
        return await client.ProjectsAsync(auth, Org(organization), cancellationToken);
    }

    public async Task<IReadOnlyList<DevOpsRepository>> RepositoriesAsync(string organization, string project, CancellationToken cancellationToken = default)
    {
        var (_, auth) = await MyAuthAsync(cancellationToken);
        return await client.RepositoriesAsync(auth, Org(organization), Required(project, "project"), cancellationToken);
    }

    public async Task<IReadOnlyList<string>> BranchesAsync(string organization, string project, string repositoryId, CancellationToken cancellationToken = default)
    {
        var (_, auth) = await MyAuthAsync(cancellationToken);
        return await client.BranchesAsync(auth, Org(organization), Required(project, "project"), Required(repositoryId, "repository_id"), cancellationToken);
    }

    public async Task<IReadOnlyList<DevOpsSkillCandidateDto>> ScanAsync(string organization, string project, string repositoryId, string branch, CancellationToken cancellationToken = default)
    {
        var (_, auth) = await MyAuthAsync(cancellationToken);
        organization = Org(organization);
        project = Required(project, "project");
        repositoryId = Required(repositoryId, "repository_id");
        branch = Branch(branch);
        var paths = await client.FilePathsAsync(auth, organization, project, repositoryId, branch, cancellationToken);
        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var result = new List<DevOpsSkillCandidateDto>();
        foreach (var path in paths.Where(p => p.EndsWith("/" + SkillPackageParser.SkillFile, StringComparison.Ordinal)).OrderBy(p => p, StringComparer.Ordinal).Take(MaxCandidates))
        {
            var folder = FolderOf(path);
            try
            {
                var bytes = await client.FileAsync(auth, organization, project, repositoryId, path, branch, cancellationToken);
                var parsed = SkillPackageParser.Parse(new Dictionary<string, byte[]> { [SkillPackageParser.SkillFile] = bytes }, storeOptions.Value.MaxSkillFileBytes, storeOptions.Value.MaxSkillTotalBytes);
                var existing = await db.Skills.AsNoTracking().FirstOrDefaultAsync(s => s.Name == parsed.Name, cancellationToken);
                string? existingName = null;
                string? error = null;
                var syncedHere = false;
                if (existing is not null)
                {
                    if (await db.AccessAsync(viewer, existing, cancellationToken) == AccessLevel.None)
                    {
                        error = $"The skill name '{parsed.Name}' is already used";
                    }
                    else
                    {
                        existingName = existing.Name;
                        syncedHere = existing.Source is { } src && src.Organization == organization && src.Project == project && src.RepositoryId == repositoryId && src.Path == folder;
                    }
                }

                result.Add(new DevOpsSkillCandidateDto(folder, parsed.Name, parsed.Description, error, existingName, syncedHere));
            }
            catch (SkillValidationException ex)
            {
                result.Add(new DevOpsSkillCandidateDto(folder, null, null, ex.Message, null, false));
            }
        }

        return result;
    }

    public async Task<SkillDetailDto> ImportAsync(DevOpsImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        var (_, auth) = await MyAuthAsync(cancellationToken);
        var organization = Org(request.Organization);
        var project = Required(request.Project, "project");
        var repositoryId = Required(request.RepositoryId, "repository_id");
        var branch = Branch(request.Branch);
        var folder = NormaliseFolder(request.Path);
        var repository = (await client.RepositoriesAsync(auth, organization, project, cancellationToken)).FirstOrDefault(r => r.Id == repositoryId)
            ?? throw new NotFoundException("Repository not found");
        var commit = await client.LatestCommitAsync(auth, organization, project, repositoryId, branch, folder, cancellationToken)
            ?? throw new NotFoundException($"{folder} was not found on {branch}");
        var files = await client.FolderAsync(auth, organization, project, repositoryId, folder, commit.CommitId, storeOptions.Value.MaxSkillTotalBytes, cancellationToken);
        var parsed = Parse(files);
        var existing = await db.Skills.AsNoTracking().Include(s => s.Versions).FirstOrDefaultAsync(s => s.Name == parsed.Name, cancellationToken);
        var publish = new SkillPublishRequest
        {
            Version = NextVersion(existing, parsed, commit.CommitId),
            Changelog = Changelog(commit, $"Imported from Azure DevOps {organization}/{project}/{repository.Name}@{branch}"),
            Files = [.. files.Select(f => ToFileRequest(f.Key, f.Value))],
            Tags = request.Tags,
            CategorySlug = request.CategorySlug,
            RepositoryUrl = repository.WebUrl,
            Visibility = request.Visibility,
        };
        var published = await skills.PublishAsync(publish, cancellationToken);

        var skill = await db.Skills.FirstAsync(s => s.Id == published.Id, cancellationToken);
        skill.Source = new SkillSource
        {
            Organization = organization,
            Project = project,
            RepositoryId = repositoryId,
            RepositoryName = repository.Name,
            Branch = branch,
            Path = folder,
            LastCommit = commit.CommitId,
            AutoUpdate = request.AutoUpdate,
            LastSyncAt = clock.GetUtcNow(),
            SyncUserId = userId,
        };
        await db.SaveChangesAsync(cancellationToken);
        return await skills.GetAsync(skill.Name, cancellationToken);
    }

    public async Task<SkillSyncResultDto> SyncAsync(string skillName, CancellationToken cancellationToken = default)
    {
        var skill = await FindManagedAsync(skillName, cancellationToken);
        return await SyncSkillAsync(skill, cancellationToken);
    }

    public async Task<SkillDetailDto> UpdateSourceAsync(string skillName, SkillSourceUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var skill = await FindManagedAsync(skillName, cancellationToken);
        var source = Copy(skill.Source!);
        source.AutoUpdate = request.AutoUpdate;

        // Whoever turns synchronisation on with their own connection takes it over.
        if (currentUser.UserId is { } uid && await db.DevOpsConnections.AnyAsync(c => c.UserId == uid, cancellationToken))
        {
            source.SyncUserId = uid;
        }

        skill.Source = source;
        await db.SaveChangesAsync(cancellationToken);
        return await skills.GetAsync(skill.Name, cancellationToken);
    }

    public async Task<int> SyncAutoUpdatedAsync(string? repositoryId, CancellationToken cancellationToken = default)
    {
        var ids = (await db.Skills.AsNoTracking().Where(s => s.Source != null).Select(s => new { s.Id, s.Source }).ToListAsync(cancellationToken))
            .Where(s => s.Source!.AutoUpdate && (repositoryId is null || s.Source.RepositoryId == repositoryId))
            .Select(s => s.Id)
            .ToList();
        var updated = 0;
        foreach (var id in ids)
        {
            var skill = await db.Skills.Include(s => s.Versions).FirstAsync(s => s.Id == id, cancellationToken);
            if ((await SyncSkillAsync(skill, cancellationToken)).Updated)
            {
                updated++;
            }
        }

        return updated;
    }

    private async Task<SkillSyncResultDto> SyncSkillAsync(SkillEntity skill, CancellationToken ct)
    {
        var source = Copy(skill.Source ?? throw new ConflictException("This skill is not synchronised from a repository"));
        var now = clock.GetUtcNow();
        try
        {
            var connection = await db.DevOpsConnections.FirstOrDefaultAsync(c => c.UserId == source.SyncUserId, ct)
                ?? throw new ConflictException("The Azure DevOps connection used to synchronise this skill is gone: connect Azure DevOps and sync again");
            var auth = await AuthAsync(connection, ct);
            var commit = await client.LatestCommitAsync(auth, source.Organization, source.Project, source.RepositoryId, source.Branch, source.Path, ct)
                ?? throw new ConflictException($"{source.Path} no longer exists on {source.Branch}");
            source.LastSyncAt = now;
            source.LastError = null;
            if (commit.CommitId == source.LastCommit)
            {
                skill.Source = source;
                await db.SaveChangesAsync(ct);
                return new SkillSyncResultDto(false, null, commit.CommitId, null);
            }

            var files = await client.FolderAsync(auth, source.Organization, source.Project, source.RepositoryId, source.Path, commit.CommitId, storeOptions.Value.MaxSkillTotalBytes, ct);
            var parsed = Parse(files);
            if (parsed.Name != skill.Name)
            {
                throw new ConflictException($"SKILL.md now names '{parsed.Name}', not '{skill.Name}'");
            }

            var version = SkillService.BuildVersion(parsed, NextVersion(skill, parsed, commit.CommitId), Changelog(commit, "Synchronised from Azure DevOps"), now);
            skill.AddVersion(version);
            db.SkillVersions.Add(version);
            skill.Description = parsed.Description;
            skill.License = parsed.License;
            skill.UpdatedAt = now;
            source.LastCommit = commit.CommitId;
            skill.Source = source;
            await db.SaveChangesAsync(ct);
            return new SkillSyncResultDto(true, version.Version, commit.CommitId, null);
        }
        catch (Exception ex) when (ex is AppException or SkillValidationException)
        {
            var failed = Copy(skill.Source!);
            failed.LastSyncAt = now;
            failed.LastError = ex.Message;
            foreach (var entry in db.SkillVersions.Local.Where(v => v.SkillId == skill.Id && db.SkillVersions.Entry(v).State == EntityState.Added).ToList())
            {
                db.SkillVersions.Entry(entry).State = EntityState.Detached;
            }

            skill.Source = failed;
            await db.SaveChangesAsync(ct);
            return new SkillSyncResultDto(false, null, null, ex.Message);
        }
    }

    private async Task<SkillEntity> FindManagedAsync(string skillName, CancellationToken ct)
    {
        var skill = await db.SkillsWithDetails().FirstOrDefaultAsync(s => s.Name == skillName, ct) ?? throw new NotFoundException("Skill not found");
        var access = await db.AccessAsync(await db.ViewerAsync(currentUser, ct), skill, ct);
        access.Ensure(AccessLevel.Manager, "Skill not found");
        if (skill.Source is null)
        {
            throw new ConflictException("This skill is not synchronised from a repository");
        }

        return skill;
    }

    private async Task<(DevOpsConnectionEntity Connection, DevOpsAuth Auth)> MyAuthAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var connection = await db.DevOpsConnections.FirstOrDefaultAsync(c => c.UserId == userId, ct)
            ?? throw new ConflictException("Connect Azure DevOps first");
        return (connection, await AuthAsync(connection, ct));
    }

    /// <summary>Authorization for a connection, refreshing an expiring OAuth token.</summary>
    private async Task<DevOpsAuth> AuthAsync(DevOpsConnectionEntity connection, CancellationToken ct)
    {
        var values = secrets.Unprotect(connection.SecretsProtected);
        if (connection.Kind == DevOpsCredentialKind.Pat)
        {
            return DevOpsAuth.Pat(values.GetValueOrDefault("pat") ?? throw new ConflictException("Reconnect Azure DevOps"));
        }

        if (connection.ExpiresAt is { } expiresAt && expiresAt <= clock.GetUtcNow().AddMinutes(2))
        {
            if (values.GetValueOrDefault("refresh_token") is not { } refresh || !Options.OAuthAvailable)
            {
                throw new ConflictException("Your Azure DevOps sign-in expired: connect again");
            }

            OAuthTokens tokens;
            try
            {
                tokens = await connector.RequestTokenAsync(
                    new Uri(Options.TokenEndpoint),
                    new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["scope"] = Options.Scope },
                    Options.ClientId,
                    Options.ClientSecret,
                    ct);
            }
            catch (UpstreamException)
            {
                throw new ConflictException("Your Azure DevOps sign-in could not be renewed: connect again");
            }

            var updated = new Dictionary<string, string>(values, StringComparer.Ordinal) { ["access_token"] = tokens.AccessToken, ["refresh_token"] = tokens.RefreshToken ?? refresh };
            connection.SecretsProtected = secrets.Protect(updated);
            connection.ExpiresAt = tokens.ExpiresAt;
            connection.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return DevOpsAuth.Bearer(tokens.AccessToken);
        }

        return DevOpsAuth.Bearer(values.GetValueOrDefault("access_token") ?? throw new ConflictException("Reconnect Azure DevOps"));
    }

    private async Task SaveConnectionAsync(Guid userId, DevOpsCredentialKind kind, string? organization, string? accountName, IReadOnlyDictionary<string, string> values, DateTimeOffset? expiresAt, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var connection = await db.DevOpsConnections.FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (connection is null)
        {
            connection = new DevOpsConnectionEntity { UserId = userId, SecretsProtected = string.Empty, CreatedAt = now };
            db.DevOpsConnections.Add(connection);
        }

        connection.Kind = kind;
        connection.Organization = organization;
        connection.AccountName = accountName;
        connection.SecretsProtected = secrets.Protect(values);
        connection.ExpiresAt = expiresAt;
        connection.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
    }

    private ParsedSkill Parse(IReadOnlyDictionary<string, byte[]> files)
    {
        try
        {
            return SkillPackageParser.Parse(files, storeOptions.Value.MaxSkillFileBytes, storeOptions.Value.MaxSkillTotalBytes);
        }
        catch (SkillValidationException ex)
        {
            throw Invalid("path", ex.Message);
        }
    }

    /// <summary>Frontmatter <c>version</c> when new, otherwise the next patch version (commit-suffixed if taken).</summary>
    internal static string NextVersion(SkillEntity? existing, ParsedSkill parsed, string commitId)
    {
        var shortCommit = commitId.Length > 8 ? commitId[..8] : commitId;
        var taken = existing?.Versions.Select(v => v.Version).ToHashSet(StringComparer.Ordinal) ?? [];
        var declared = parsed.Frontmatter["version"]?.ToString() ?? parsed.Frontmatter["metadata"]?["version"]?.ToString();
        if (declared is { Length: > 0 and <= 50 } && Naming.VersionRegex().IsMatch(declared) && !taken.Contains(declared))
        {
            return declared;
        }

        var next = existing?.LatestVersion?.Version is { } latest
            ? SemverRegex().Match(latest) is { Success: true } m
                ? $"{m.Groups[1].Value}.{m.Groups[2].Value}.{int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) + 1}"
                : $"{latest}-{shortCommit}"
            : "1.0.0";
        return taken.Contains(next) ? $"{next}+{shortCommit}" : next;
    }

    private static string Changelog(DevOpsCommit commit, string prefix)
    {
        var message = commit.Comment?.Split('\n', 2)[0].Trim();
        var text = $"{prefix} (commit {commit.CommitId[..Math.Min(8, commit.CommitId.Length)]})" + (string.IsNullOrEmpty(message) ? string.Empty : $": {message}");
        return text.Length > 1000 ? text[..1000] : text;
    }

    private static SkillFileRequest ToFileRequest(string path, byte[] data)
    {
        var text = data.Length > 0 && !data.Contains((byte)0) && TryUtf8(data, out var decoded) ? decoded : null;
        return text is not null
            ? new SkillFileRequest { Path = path, Content = text }
            : new SkillFileRequest { Path = path, Content = Convert.ToBase64String(data), IsBinary = true };
    }

    private static bool TryUtf8(byte[] data, out string text)
    {
        try
        {
            text = new UTF8Encoding(false, true).GetString(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }
    }

    private static SkillSource Copy(SkillSource s) => new()
    {
        Provider = s.Provider,
        Organization = s.Organization,
        Project = s.Project,
        RepositoryId = s.RepositoryId,
        RepositoryName = s.RepositoryName,
        Branch = s.Branch,
        Path = s.Path,
        LastCommit = s.LastCommit,
        AutoUpdate = s.AutoUpdate,
        LastSyncAt = s.LastSyncAt,
        LastError = s.LastError,
        SyncUserId = s.SyncUserId,
    };

    private static string FolderOf(string skillMdPath)
    {
        var folder = skillMdPath[..skillMdPath.LastIndexOf('/')];
        return folder.Length == 0 ? "/" : folder;
    }

    private static string NormaliseFolder(string? path)
    {
        var p = "/" + (path ?? string.Empty).Trim().Trim('/');
        if (p.Contains("..", StringComparison.Ordinal) || p.Contains('\\', StringComparison.Ordinal))
        {
            throw Invalid("path", "Invalid folder");
        }

        return p.EndsWith("/" + SkillPackageParser.SkillFile, StringComparison.Ordinal) ? FolderOf(p) : p;
    }

    private static string Org(string organization) =>
        OrganizationRegex().IsMatch(organization ?? string.Empty) ? organization! : throw Invalid("organization", "Invalid organization");

    private static string Branch(string? branch)
    {
        var b = (branch ?? string.Empty).Trim();
        b = b.StartsWith("refs/heads/", StringComparison.Ordinal) ? b["refs/heads/".Length..] : b;
        return b.Length is > 0 and <= 250 ? b : throw Invalid("branch", "Choose a branch");
    }

    private static string Required(string? value, string field) =>
        string.IsNullOrWhiteSpace(value) || value.Length > 256 ? throw Invalid(field, "Required") : value.Trim();

    private static string? SafePath(string? path) => path is { Length: > 1 } p && p.StartsWith('/') && !p.StartsWith("//", StringComparison.Ordinal) ? p : null;

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static ValidationException Invalid(string field, string message) => new(message, new Dictionary<string, string[]> { [field] = [message] });

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$")]
    private static partial Regex OrganizationRegex();

    [GeneratedRegex(@"^(\d+)\.(\d+)\.(\d+)")]
    private static partial Regex SemverRegex();
}
