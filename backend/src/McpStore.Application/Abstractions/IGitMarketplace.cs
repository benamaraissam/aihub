namespace McpStore.Application.Abstractions;

/// <summary>Raw CGI response of <c>git http-backend</c>.</summary>
public sealed record GitHttpResponse(int StatusCode, IReadOnlyDictionary<string, string> Headers, byte[] Body);

/// <summary>Raw smart-HTTP request forwarded to <c>git http-backend</c>.</summary>
public sealed record GitHttpRequest(string Method, string Path, string QueryString, string? ContentType, string? ContentEncoding, string? GitProtocol, byte[] Body);

/// <summary>The marketplace as a bare git repository served over the git smart HTTP protocol.</summary>
public interface IGitMarketplace
{
    /// <summary>Absolute path of the bare repository.</summary>
    string RepositoryPath { get; }

    /// <summary>Commits the tree when it differs from the last synced fingerprint (cheap no-op otherwise).</summary>
    Task EnsureSyncedAsync(IReadOnlyDictionary<string, byte[]> files, string fingerprint, CancellationToken cancellationToken = default);

    /// <summary>Runs <c>git http-backend</c> for one request.</summary>
    Task<GitHttpResponse> HandleAsync(GitHttpRequest request, CancellationToken cancellationToken = default);
}
