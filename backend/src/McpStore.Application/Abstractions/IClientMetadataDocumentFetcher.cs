using System.Text.Json.Nodes;

namespace McpStore.Application.Abstractions;

/// <summary>
/// Downloads an OAuth Client ID Metadata Document (the client id is an HTTPS URL describing the client). The
/// implementation guards against SSRF: HTTPS only, public addresses only, no redirects, small size and time limits.
/// </summary>
public interface IClientMetadataDocumentFetcher
{
    /// <exception cref="OAuth.OAuthException"><c>invalid_client</c> when the document cannot be fetched or parsed.</exception>
    Task<JsonObject> FetchAsync(Uri clientId, CancellationToken cancellationToken);
}
