using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.OAuth;
using McpStore.Application.Options;
using Microsoft.Extensions.Logging;

namespace McpStore.Infrastructure.OAuth;

/// <summary>
/// Fetches OAuth Client ID Metadata Documents. The URL comes from an anonymous caller, so the request is locked down:
/// HTTPS only, no redirects, at most <see cref="MaxBytes"/> bytes in <see cref="Timeout"/>, and the connection is
/// refused when the host resolves to a loopback, private or link-local address (checked at connect time, so DNS
/// rebinding cannot bypass it) unless <see cref="OAuthServerOptions.AllowPrivateNetworkMetadata"/> is set. Behind the
/// proxy configured for the process (<c>HTTPS_PROXY</c> / system proxy), the proxy hop is trusted and the client's own
/// host must still resolve to a public address.
/// </summary>
internal sealed partial class ClientMetadataDocumentFetcher(IHttpClientFactory httpFactory, ILogger<ClientMetadataDocumentFetcher> logger)
    : IClientMetadataDocumentFetcher
{
    public const string HttpClientName = "oauth-client-metadata";

    public const int MaxBytes = 16 * 1024;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public async Task<JsonObject> FetchAsync(Uri clientId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clientId);
        if (clientId.Scheme != Uri.UriSchemeHttps)
        {
            throw OAuthException.InvalidClient("Client metadata documents must be served over HTTPS");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, clientId);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await httpFactory.CreateClient(HttpClientName)
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw OAuthException.InvalidClient($"The client metadata document returned HTTP {(int)response.StatusCode}");
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                throw OAuthException.InvalidClient("The client metadata document is too large");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[MaxBytes + 1];
            var read = 0;
            int n;
            while (read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), timeout.Token)) > 0)
            {
                read += n;
            }

            if (read > MaxBytes)
            {
                throw OAuthException.InvalidClient("The client metadata document is too large");
            }

            return JsonNode.Parse(buffer.AsSpan(0, read)) as JsonObject
                ?? throw OAuthException.InvalidClient("The client metadata document is not a JSON object");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            var reason = ex is OperationCanceledException ? $"no answer within {Timeout.TotalSeconds:0}s" : ex.GetBaseException().Message;
            LogFetchFailed(logger, clientId.Host, reason);
            throw OAuthException.InvalidClient(
                $"The store could not download this application's client metadata document from {clientId.Host}. "
                + "Ask your administrator to check that the store can reach it (proxy, firewall).");
        }
    }

    /// <summary>The primary handler: no redirects, no cookies, public addresses only.</summary>
    public static SocketsHttpHandler CreateHandler(OAuthServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = Timeout,
            ConnectCallback = async (context, cancellationToken) =>
            {
                var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
                IPAddress[] allowed;
                if (ProxyTarget(context.InitialRequestMessage, context.DnsEndPoint.Host) is { } target)
                {
                    // Connecting to the configured proxy (often on 127.0.0.1 or a private address, e.g. a corporate
                    // agent): trust it, but the client's host must still be public. The proxy resolves it again,
                    // so rebinding is limited by the proxy.
                    await EnsurePublicAsync(target, options, cancellationToken);
                    allowed = addresses;
                }
                else
                {
                    allowed = addresses.Where(a => options.AllowPrivateNetworkMetadata || IsPublic(a)).ToArray();
                }

                if (allowed.Length == 0)
                {
                    throw new HttpRequestException($"'{context.DnsEndPoint.Host}' does not resolve to a public address");
                }

                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
    }

    /// <summary>
    /// The host the request is really for when this socket goes to the proxy configured for the process, else
    /// <c>null</c>. HTTPS through a proxy opens a tunnel with a <c>CONNECT</c> request addressed to the proxy, whose
    /// <c>Host</c> header names the destination; a plain proxied request keeps the destination in its URI.
    /// </summary>
    public static string? ProxyTarget(HttpRequestMessage request, string connectHost)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Method == HttpMethod.Connect)
        {
            var authority = request.Headers.Host;
            if (string.IsNullOrEmpty(authority) || !Uri.TryCreate($"https://{authority}", UriKind.Absolute, out var destination))
            {
                throw new HttpRequestException("The proxy tunnel has no destination host");
            }

            return destination.IdnHost;
        }

        var host = request.RequestUri?.IdnHost;
        return !string.IsNullOrEmpty(host) && !string.Equals(host, connectHost, StringComparison.OrdinalIgnoreCase) ? host : null;
    }

    private static async Task EnsurePublicAsync(string host, OAuthServerOptions options, CancellationToken ct)
    {
        if (options.AllowPrivateNetworkMetadata)
        {
            return;
        }

        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        if (addresses.Length == 0 || !addresses.All(IsPublic))
        {
            throw new HttpRequestException($"'{host}' does not resolve to a public address");
        }
    }

    /// <summary>Not loopback, private (RFC 1918 / ULA), link-local, CGNAT, multicast or unspecified.</summary>
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !(address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal || address.IsIPv6Multicast);
        }

        var b = address.GetAddressBytes();
        return !(b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
            || b[0] == 0
            || b[0] >= 224);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Client metadata document on {Host} could not be fetched: {Reason}")]
    private static partial void LogFetchFailed(ILogger logger, string host, string reason);
}
