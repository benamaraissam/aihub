namespace McpStore.Application.Abstractions;

/// <summary>Authorization header value for Azure DevOps (<c>Bearer</c> OAuth token or <c>Basic</c> PAT).</summary>
public sealed record DevOpsAuth(string Scheme, string Parameter)
{
    public static DevOpsAuth Bearer(string token) => new("Bearer", token);

    public static DevOpsAuth Pat(string pat) => new("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(":" + pat)));
}

public sealed record DevOpsProfile(string Id, string DisplayName);

public sealed record DevOpsProject(string Id, string Name);

public sealed record DevOpsRepository(string Id, string Name, string? DefaultBranch, string? WebUrl);

public sealed record DevOpsCommit(string CommitId, string? Comment);

/// <summary>Azure DevOps REST (implemented in Infrastructure). Failures surface as application exceptions.</summary>
public interface IAzureDevOpsClient
{
    Task<DevOpsProfile> ProfileAsync(DevOpsAuth auth, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> OrganizationsAsync(DevOpsAuth auth, string memberId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DevOpsProject>> ProjectsAsync(DevOpsAuth auth, string organization, CancellationToken cancellationToken);

    Task<IReadOnlyList<DevOpsRepository>> RepositoriesAsync(DevOpsAuth auth, string organization, string project, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> BranchesAsync(DevOpsAuth auth, string organization, string project, string repositoryId, CancellationToken cancellationToken);

    /// <summary>Every file path (blob) of the branch, starting with <c>/</c>.</summary>
    Task<IReadOnlyList<string>> FilePathsAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string branch, CancellationToken cancellationToken);

    /// <summary>Latest commit of the branch that touched <paramref name="path"/>.</summary>
    Task<DevOpsCommit?> LatestCommitAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string branch, string path, CancellationToken cancellationToken);

    Task<byte[]> FileAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string path, string branch, CancellationToken cancellationToken);

    /// <summary>Files under <paramref name="path"/> at a commit, keyed by path relative to that folder.</summary>
    Task<IReadOnlyDictionary<string, byte[]>> FolderAsync(DevOpsAuth auth, string organization, string project, string repositoryId, string path, string commitId, int maxTotalBytes, CancellationToken cancellationToken);
}
