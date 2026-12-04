using EntraMcpServer;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

// Sample remote MCP server protected by Microsoft Entra ID. It accepts only access tokens issued for its own API
// (api://<client-id>/access_as_user), so MCP Store's gateway reaches it with "Act as each user" → On-Behalf-Of.
var builder = WebApplication.CreateBuilder(args);

var tenantId = Required(builder.Configuration, "Entra:TenantId");
var clientId = Required(builder.Configuration, "Entra:ClientId");
var publicUrl = (builder.Configuration["PublicUrl"] ?? "http://127.0.0.1:5090").TrimEnd('/');
var authority = $"https://login.microsoftonline.com/{tenantId}/v2.0";

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        // 401 answers carry WWW-Authenticate: Bearer resource_metadata=".../.well-known/oauth-protected-resource".
        options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.MapInboundClaims = false;
        // Both Entra ID token versions: v2 (issuer .../v2.0, aud = app id) and v1 (issuer sts.windows.net, aud = api://...).
        options.TokenValidationParameters.ValidIssuers = [authority, $"https://sts.windows.net/{tenantId}/"];
        options.TokenValidationParameters.ValidAudiences = [clientId, $"api://{clientId}"];
        options.Events = new JwtBearerEvents
        {
            // A token for this API without the delegated scope (for example an app-only token) is refused.
            OnTokenValidated = context =>
            {
                var scopes = context.Principal?.FindFirst("scp")?.Value.Split(' ') ?? [];
                if (!scopes.Contains(Scopes.AccessAsUser, StringComparer.Ordinal))
                {
                    context.Fail($"The token has no '{Scopes.AccessAsUser}' scope");
                }

                return Task.CompletedTask;
            },
        };
    })
    .AddMcp(options => options.ResourceMetadata = new ProtectedResourceMetadata
    {
        Resource = $"{publicUrl}/mcp",
        AuthorizationServers = [authority],
        ScopesSupported = [$"api://{clientId}/{Scopes.AccessAsUser}"],
        ResourceName = "Entra sample MCP server",
    });

builder.Services.AddAuthorization();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMcpServer()
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<IdentityTools>();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/", () => Results.Text($"Entra sample MCP server. MCP endpoint: {publicUrl}/mcp"));
app.MapMcp("/mcp").RequireAuthorization();
await app.RunAsync();

static string Required(IConfiguration configuration, string key) =>
    configuration[key] is { Length: > 0 } value && !value.StartsWith('<')
        ? value
        : throw new InvalidOperationException($"Set {key} (see samples/EntraMcpServer/README.md)");
