using System.ComponentModel;
using System.Security.Claims;
using ModelContextProtocol.Server;

namespace EntraMcpServer;

/// <summary>Scope this server requires in its access tokens.</summary>
public static class Scopes
{
    public const string AccessAsUser = "access_as_user";
}

/// <summary>What the caller's Entra ID token says: shows that the gateway calls this server as the signed-in user.</summary>
[McpServerToolType]
public sealed class IdentityTools(IHttpContextAccessor http)
{
    private ClaimsPrincipal User => http.HttpContext?.User ?? new ClaimsPrincipal();

    [McpServerTool(Name = "whoami", ReadOnly = true, Idempotent = true)]
    [Description("Returns who is calling this server according to the Entra ID access token it received: user name, object id, tenant, scopes, and the application that obtained the token (MCP Store's app when the gateway uses On-Behalf-Of).")]
    public Caller WhoAmI() => new(
        Claim("name"),
        Claim("preferred_username") ?? Claim("upn") ?? Claim("email"),
        Claim("oid"),
        Claim("tid"),
        Claim("scp"),
        Claim("azp") ?? Claim("appid"),
        Claim("ver"));

    [McpServerTool(Name = "greet", ReadOnly = true, Idempotent = true)]
    [Description("Greets the signed-in user by name.")]
    public string Greet([Description("Optional greeting, e.g. 'Bonjour'.")] string? greeting = null) =>
        $"{greeting ?? "Hello"}, {Claim("name") ?? Claim("preferred_username") ?? "unknown user"}! This answer comes from the Entra sample MCP server.";

    private string? Claim(string type) => User.FindFirst(type)?.Value;
}

/// <summary>The caller as seen by this server.</summary>
public sealed record Caller(
    string? Name,
    string? Username,
    string? ObjectId,
    string? TenantId,
    string? Scopes,
    string? ClientApplicationId,
    string? TokenVersion);
