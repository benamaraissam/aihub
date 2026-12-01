using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.OAuth;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>Stands in for the web: client metadata documents served by URL (tests never fetch real URLs).</summary>
public sealed class FakeClientMetadataDocuments : IClientMetadataDocumentFetcher
{
    private readonly ConcurrentDictionary<string, JsonObject> _documents = new(StringComparer.Ordinal);

    public void Serve(string url, JsonObject document) => _documents[url] = document;

    public Task<JsonObject> FetchAsync(Uri clientId, CancellationToken cancellationToken) =>
        _documents.TryGetValue(clientId.OriginalString, out var document)
            ? Task.FromResult((JsonObject)document.DeepClone())
            : throw OAuthException.InvalidClient("The client metadata document returned HTTP 404");
}
