using McpStore.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace McpStore.Infrastructure.Gateway;

/// <summary>Adds the remote connection credential (API key or OAuth access token) to each upstream request.</summary>
internal sealed class ConnectionCredentialHandler(IServiceScopeFactory scopes, Guid serverId, Guid? userId, TimeProvider clock)
    : DelegatingHandler(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyDictionary<string, string> _headers = new Dictionary<string, string>();
    private DateTimeOffset _expires = DateTimeOffset.MinValue;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Headers from the caller's client first; values the store provides (admin headers, connection) win.
        if (GatewayClientHeaders.Current is { Count: > 0 } forwarded)
        {
            foreach (var (name, value) in forwarded)
            {
                if (!request.Headers.Contains(name))
                {
                    request.Headers.TryAddWithoutValidation(name, value);
                }
            }
        }

        foreach (var (name, value) in await HeadersAsync(cancellationToken))
        {
            request.Headers.Remove(name);
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, string>> HeadersAsync(CancellationToken ct)
    {
        if (clock.GetUtcNow() < _expires)
        {
            return _headers;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (clock.GetUtcNow() < _expires)
            {
                return _headers;
            }

            await using var scope = scopes.CreateAsyncScope();
            _headers = await scope.ServiceProvider.GetRequiredService<IConnectionCredentials>().HeadersAsync(serverId, userId, ct);
            _expires = clock.GetUtcNow().Add(CacheFor);
            return _headers;
        }
        finally
        {
            _gate.Release();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gate.Dispose();
        }

        base.Dispose(disposing);
    }
}
