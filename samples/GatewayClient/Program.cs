using System.Text;
using System.Text.Json;
using GatewayClient;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

// Sample client app with its own Entra ID registration: it signs the user in for the store's backend API
// (api://<store-backend-app>/<scope>), then calls an MCP Store gateway URL with that token. The gateway exchanges the
// token On-Behalf-Of for the server's API: no store sign-in, MCP client grant or website sign-in is needed.
var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddJsonFile("appsettings.Development.json", optional: true)
    .AddEnvironmentVariables("GATEWAYCLIENT_")
    .AddCommandLine(args)
    .Build();

var tenantId = Required("Entra:TenantId");
var clientId = Required("Entra:ClientId");
var scope = Required("Entra:Scope");
var gatewayUrl = Required("GatewayUrl");
var toolName = configuration["Tool"] is { Length: > 0 } t ? t : "whoami";

using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
using var http = new HttpClient();
var tokens = await new EntraSignIn(tenantId, clientId, http).SignInAsync(scope, cts.Token);
Describe(tokens.AccessToken);

Console.WriteLine($"\nConnecting to {gatewayUrl} ...");
await using var client = await McpClient.CreateAsync(
    new HttpClientTransport(new HttpClientTransportOptions
    {
        Endpoint = new Uri(gatewayUrl),
        Name = "MCP Store gateway client sample",
        TransportMode = HttpTransportMode.StreamableHttp,
        AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {tokens.AccessToken}" },
    }),
    cancellationToken: cts.Token);

Console.WriteLine($"Connected to {client.ServerInfo?.Name} {client.ServerInfo?.Version}");
var tools = await client.ListToolsAsync(cancellationToken: cts.Token);
Console.WriteLine($"Tools: {string.Join(", ", tools.Select(tool => tool.Name))}");

if (tools.Any(tool => tool.Name == toolName))
{
    var result = await client.CallToolAsync(toolName, new Dictionary<string, object?>(), cancellationToken: cts.Token);
    Console.WriteLine($"\n{toolName}:");
    foreach (var block in result.Content.OfType<TextContentBlock>())
    {
        Console.WriteLine(Pretty(block.Text));
    }
}

return 0;

string Required(string key) =>
    configuration[key] is { Length: > 0 } value && !value.Contains('<', StringComparison.Ordinal)
        ? value
        : throw new InvalidOperationException($"Set {key} (see samples/GatewayClient/README.md)");

// What the gateway receives: a token of the store's API obtained by this app (the token itself is not printed).
static void Describe(string accessToken)
{
    var payload = accessToken.Split('.')[1].Replace('-', '+').Replace('_', '/');
    payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
    using var claims = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
    string? Claim(string name) => claims.RootElement.TryGetProperty(name, out var v) ? v.ToString() : null;
    Console.WriteLine($"Signed in as {Claim("name")} ({Claim("preferred_username")})");
    Console.WriteLine($"Token for the store: aud={Claim("aud")} azp={Claim("azp")} scp={Claim("scp")} ver={Claim("ver")}");
}

static string Pretty(string text)
{
    try
    {
        using var json = JsonDocument.Parse(text);
        return JsonSerializer.Serialize(json.RootElement, Indented);
    }
    catch (JsonException)
    {
        return text;
    }
}

internal static partial class Program
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
}
