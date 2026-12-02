using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Domain.Enums;
using McpStore.Infrastructure.Mcp;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;

namespace McpStore.Infrastructure.Remote;

/// <summary>Outbound HTTP to remote MCP servers and their OAuth authorization servers.</summary>
public sealed partial class RemoteConnector(IHttpClientFactory httpFactory, TimeProvider clock, ILoggerFactory loggerFactory) : IRemoteConnector
{
    public const string HttpClientName = "remote-mcp";
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(20);
    private readonly ILogger _logger = loggerFactory.CreateLogger<RemoteConnector>();

    public async Task<OAuthDiscovery> DiscoverAsync(Uri serverUrl, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(serverUrl);
        var http = httpFactory.CreateClient(HttpClientName);

        // 1. An unauthenticated initialize tells whether auth is required and (RFC 9728) where the metadata is.
        var requiresAuth = false;
        Uri? metadataUrl = null;
        var challenge = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var probe = new HttpRequestMessage(HttpMethod.Post, serverUrl)
            {
                Content = JsonContent.Create(new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = 1,
                    ["method"] = "initialize",
                    ["params"] = new JsonObject
                    {
                        ["protocolVersion"] = "2025-06-18",
                        ["capabilities"] = new JsonObject(),
                        ["clientInfo"] = new JsonObject { ["name"] = "mcp-store", ["version"] = "1.0.0" },
                    },
                }),
            };
            probe.Headers.Accept.ParseAdd("application/json");
            probe.Headers.Accept.ParseAdd("text/event-stream");
            using var response = await http.SendAsync(probe, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                requiresAuth = true;
                challenge = ChallengeParameters(response.Headers.TryGetValues("WWW-Authenticate", out var values) ? values : []);

                if (challenge.TryGetValue("resource_metadata", out var rm) && Uri.TryCreate(serverUrl, rm, out var u))
                {
                    metadataUrl = u;
                }
            }
        }
        catch (HttpRequestException ex)
        {
            throw new UpstreamException($"The server could not be reached: {ex.Message}");
        }

        // 2. Protected resource metadata (RFC 9728), path-aware then at the root.
        var resourceDoc = metadataUrl is not null ? await GetJsonAsync(http, metadataUrl, cancellationToken) : null;
        resourceDoc ??= await FirstJsonAsync(http, WellKnown(serverUrl, "oauth-protected-resource"), cancellationToken);
        var resource = resourceDoc?["resource"]?.GetValue<string>();
        var servers = Strings(resourceDoc?["authorization_servers"]);
        var scopes = Strings(resourceDoc?["scopes_supported"]);

        // Servers that skip RFC 9728 often still name their authorization server in the challenge (Entra ID / App
        // Service authentication: authorization_uri="https://login.microsoftonline.com/<tenant>/oauth2/authorize",
        // resource_id="<app id>").
        if (servers.Count == 0 && IssuerFromAuthorizationUri(challenge.GetValueOrDefault("authorization_uri")) is { } issuerFromChallenge)
        {
            servers = [issuerFromChallenge];
        }

        if (scopes.Count == 0 && challenge.GetValueOrDefault("scope") is { Length: > 0 } challengeScope)
        {
            scopes = [.. challengeScope.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
        }

        if (scopes.Count == 0 && (challenge.GetValueOrDefault("resource_id") ?? challenge.GetValueOrDefault("resource")) is { Length: > 0 } resourceId)
        {
            scopes = [resourceId.TrimEnd('/') + "/.default"];
        }

        // 3. Authorization server metadata (RFC 8414 / OIDC); legacy servers host it at their own origin.
        var issuers = servers.Count > 0 ? servers.Select(s => new Uri(s)).ToList() : [new Uri(serverUrl.GetLeftPart(UriPartial.Authority))];
        JsonNode? asDoc = null;
        foreach (var issuer in issuers)
        {
            asDoc = await FirstJsonAsync(http, [.. WellKnown(issuer, "oauth-authorization-server"), .. WellKnown(issuer, "openid-configuration"), new Uri(issuer.ToString().TrimEnd('/') + "/.well-known/openid-configuration")], cancellationToken);
            if (asDoc is not null)
            {
                break;
            }
        }

        if (scopes.Count == 0)
        {
            scopes = Strings(asDoc?["scopes_supported"]).Where(s => s is not ("openid" or "profile" or "email" or "address" or "phone")).ToList();
        }

        return new OAuthDiscovery(
            requiresAuth || resourceDoc is not null,
            resource,
            servers,
            asDoc?["authorization_endpoint"]?.GetValue<string>(),
            asDoc?["token_endpoint"]?.GetValue<string>(),
            asDoc?["registration_endpoint"]?.GetValue<string>(),
            scopes)
        {
            Issuer = asDoc?["issuer"]?.GetValue<string>(),
            GrantTypesSupported = asDoc?["grant_types_supported"] is JsonArray grants ? Strings(grants) : [],
        };
    }

    public async Task<OAuthClientRegistration> RegisterClientAsync(Uri registrationEndpoint, string redirectUri, string clientName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(registrationEndpoint);
        ArgumentNullException.ThrowIfNull(redirectUri);
        var http = httpFactory.CreateClient(HttpClientName);
        var body = new JsonObject
        {
            ["client_name"] = clientName,
            ["redirect_uris"] = new JsonArray([.. redirectUri.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(u => (JsonNode)JsonValue.Create(u))]),
            ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
            ["response_types"] = new JsonArray("code"),
            ["token_endpoint_auth_method"] = "none",
        };
        using var response = await SendAsync(http, new HttpRequestMessage(HttpMethod.Post, registrationEndpoint) { Content = JsonContent.Create(body) }, cancellationToken);
        var json = await ReadJsonAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode || json?["client_id"]?.GetValue<string>() is not { Length: > 0 } clientId)
        {
            throw new UpstreamException($"Client registration failed ({(int)response.StatusCode}): {OAuthError(json)}");
        }

        return new OAuthClientRegistration(clientId, json["client_secret"]?.GetValue<string>());
    }

    public async Task<OAuthTokens> RequestTokenAsync(Uri tokenEndpoint, IReadOnlyDictionary<string, string> form, string? clientId, string? clientSecret, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tokenEndpoint);
        ArgumentNullException.ThrowIfNull(form);
        var http = httpFactory.CreateClient(HttpClientName);
        var fields = new Dictionary<string, string>(form, StringComparer.Ordinal);
        var request = new HttpRequestMessage(HttpMethod.Post, tokenEndpoint);
        if (!string.IsNullOrEmpty(clientSecret) && clientId is not null)
        {
            var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(clientSecret)}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
        }
        else if (clientId is not null)
        {
            fields["client_id"] = clientId;
        }

        request.Content = new FormUrlEncodedContent(fields);
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await SendAsync(http, request, cancellationToken);
        var json = await ReadJsonAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode || json?["access_token"]?.GetValue<string>() is not { Length: > 0 } accessToken)
        {
            LogTokenFailed(_logger, tokenEndpoint.Host, (int)response.StatusCode, json?["error"]?.ToString());
            throw new UpstreamException($"The authorization server refused the token request ({(int)response.StatusCode}): {OAuthError(json)}", rejected: (int)response.StatusCode is 400 or 401);
        }

        DateTimeOffset? expiresAt = json["expires_in"] is JsonValue v && (v.TryGetValue<long>(out var seconds) || long.TryParse(v.ToString(), out seconds))
            ? clock.GetUtcNow().AddSeconds(seconds)
            : null;
        return new OAuthTokens(accessToken, json["refresh_token"]?.GetValue<string>(), expiresAt);
    }

    public async Task<McpProbe> ProbeAsync(Uri serverUrl, TransportType transport, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(serverUrl);
        ArgumentNullException.ThrowIfNull(headers);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProbeTimeout);
        try
        {
            var http = httpFactory.CreateClient(HttpClientName);
            await using var mcpTransport = new HttpClientTransport(
                new HttpClientTransportOptions
                {
                    Endpoint = serverUrl,
                    Name = "connection-test",
                    TransportMode = transport == TransportType.Sse ? HttpTransportMode.Sse : HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase),
                    ConnectionTimeout = ProbeTimeout,
                },
                http,
                loggerFactory,
                ownsHttpClient: false);
            await using var client = await McpClient.CreateAsync(
                mcpTransport,
                new McpClientOptions { ClientInfo = new() { Name = "mcp-store", Version = "1.0.0" } },
                loggerFactory,
                timeout.Token);
            var tools = await McpToolDefinitions.ListAsync(client, timeout.Token);
            return new McpProbe(true, client.ServerInfo?.Name, tools, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogProbeFailed(_logger, serverUrl.Host, ex.GetType().Name);
            var message = ex is OperationCanceledException ? "Timed out" : ex.Message;
            return McpProbe.Failed(message);
        }
    }

    /// <summary>Parameters of <c>WWW-Authenticate</c> challenges (first value wins), e.g. <c>resource_metadata</c>, <c>authorization_uri</c>.</summary>
    public static Dictionary<string, string> ChallengeParameters(IEnumerable<string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in headers)
        {
            foreach (Match m in ChallengeParam().Matches(header))
            {
                result.TryAdd(m.Groups[1].Value, m.Groups[2].Value);
            }
        }

        return result;
    }

    /// <summary><c>…/{tenant}/oauth2[/v2.0]/authorize</c> → the issuer (Entra ID: <c>…/{tenant}/v2.0</c>).</summary>
    public static string? IssuerFromAuthorizationUri(string? authorizationUri)
    {
        if (!Uri.TryCreate(authorizationUri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var path = uri.AbsolutePath;
        var cut = path.IndexOf("/oauth2", StringComparison.OrdinalIgnoreCase);
        if (cut < 0)
        {
            cut = path.LastIndexOf('/');
        }

        var issuer = uri.GetLeftPart(UriPartial.Authority) + path[..Math.Max(cut, 0)];
        var entra = uri.IdnHost.StartsWith("login.", StringComparison.OrdinalIgnoreCase) && uri.IdnHost.Contains("microsoftonline", StringComparison.OrdinalIgnoreCase);
        return entra ? issuer + "/v2.0" : issuer;
    }

    private static IEnumerable<Uri> WellKnown(Uri baseUrl, string name)
    {
        var origin = baseUrl.GetLeftPart(UriPartial.Authority);
        var path = baseUrl.AbsolutePath.TrimEnd('/');
        if (path.Length > 0)
        {
            yield return new Uri($"{origin}/.well-known/{name}{path}");
        }

        yield return new Uri($"{origin}/.well-known/{name}");
    }

    private static async Task<JsonNode?> FirstJsonAsync(HttpClient http, IEnumerable<Uri> urls, CancellationToken ct)
    {
        foreach (var url in urls.Distinct())
        {
            if (await GetJsonAsync(http, url, ct) is { } doc)
            {
                return doc;
            }
        }

        return null;
    }

    private static async Task<JsonNode?> GetJsonAsync(HttpClient http, Uri url, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(url, ct);
            return response.IsSuccessStatusCode ? await ReadJsonAsync(response, ct) as JsonObject : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private static async Task<JsonNode?> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            return text.Length == 0 ? null : JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using (request)
            {
                return await http.SendAsync(request, ct);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new UpstreamException($"The authorization server could not be reached: {ex.Message}");
        }
    }

    private static List<string> Strings(JsonNode? node) =>
        node is JsonArray array ? [.. array.Select(n => n?.ToString()).OfType<string>().Where(s => s.Length > 0)] : [];

    private static string OAuthError(JsonNode? json) =>
        json?["error_description"]?.ToString() ?? json?["error"]?.ToString() ?? "unexpected response";

    /// <summary><c>name="value"</c> or <c>name=value</c> parameters of a <c>WWW-Authenticate</c> challenge.</summary>
    [GeneratedRegex("([A-Za-z_][A-Za-z0-9_-]*)\\s*=\\s*\"?([^\",]*)\"?")]
    private static partial Regex ChallengeParam();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Token request to {Host} failed with {Status} ({Error})")]
    private static partial void LogTokenFailed(ILogger logger, string host, int status, string? error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Connection test to {Host} failed ({ErrorType})")]
    private static partial void LogProbeFailed(ILogger logger, string host, string errorType);
}
