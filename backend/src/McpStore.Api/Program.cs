using McpStore.Api.Mcp;
using System.Text.Json;
using System.Threading.RateLimiting;
using McpStore.Api.Authentication;
using McpStore.Api.Controllers;
using McpStore.Api.DevIdp;
using McpStore.Api.ErrorHandling;
using McpStore.Api.OAuth;
using McpStore.Application;
using McpStore.Application.Options;
using McpStore.Infrastructure;
using McpStore.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// preserveStaticLogger: each host logs through its own pipeline (several hosts run side by side in the tests).
builder.Host.UseSerilog(
    (context, services, logger) => logger
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture),
    preserveStaticLogger: true);

// ---- Options -------------------------------------------------------------------------------
builder.Services.AddOptions<StoreOptions>().Bind(builder.Configuration.GetSection(StoreOptions.SectionName))
    .Validate(o => Uri.IsWellFormedUriString(o.PublicUrl, UriKind.Absolute), "Store:PublicUrl must be an absolute URL")
    .ValidateOnStart();
builder.Services.AddOptions<AuthOptions>().Configure(o => AuthConfiguration.Bind(builder.Configuration, o));
builder.Services.AddOptions<DevIdpOptions>().Bind(builder.Configuration.GetSection(DevIdpOptions.SectionName));
builder.Services.AddOptions<OAuthServerOptions>().Bind(builder.Configuration.GetSection(OAuthServerOptions.SectionName))
    .Validate<IOptions<StoreOptions>>(
        (o, store) => Uri.TryCreate(o.ResolveCallbackUrl(store.Value), UriKind.Absolute, out var callback)
            && string.Equals(callback.Host, new Uri(store.Value.PublicBase).Host, StringComparison.OrdinalIgnoreCase),
        "OAuthServer:CallbackUrl must be an absolute URL on the host of Store:PublicUrl (the sign-in is bound to the browser with a cookie)")
    .ValidateOnStart();
builder.Services.AddOptions<AzureDevOpsOptions>().Bind(builder.Configuration.GetSection(AzureDevOpsOptions.SectionName))
    .PostConfigure<IConfiguration>((o, configuration) =>
    {
        // Same Entra app as the Microsoft sign-in unless configured otherwise (it needs a client secret and a Web redirect URI).
        o.ClientId ??= AuthConfiguration.ProviderSetting(configuration, "AzureAd", "ClientId");
        o.TenantId ??= AuthConfiguration.ProviderSetting(configuration, "AzureAd", "TenantId");
    });

// ---- Layers --------------------------------------------------------------------------------
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddMemoryCache();
builder.Services.AddStoreAuthentication(builder.Configuration);
builder.Services.AddStoreMcp();
builder.Services.AddStoreOAuthServer();

// ---- Web -----------------------------------------------------------------------------------
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        // REST contract uses snake_case (same as the reference implementation); documents built with
        // JsonObject (server.json, marketplace.json, MCP client configs) keep their own key casing.
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        o.JsonSerializerOptions.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never;
    });
builder.Services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = context =>
{
    var problem = new ValidationProblemDetails(context.ModelState)
    {
        Status = StatusCodes.Status422UnprocessableEntity,
        Title = "Validation failed",
        Detail = string.Join("; ", context.ModelState.Where(kv => kv.Value?.Errors.Count > 0)
            .SelectMany(kv => kv.Value!.Errors.Select(e => string.IsNullOrEmpty(kv.Key) ? e.ErrorMessage : $"{kv.Key}: {e.ErrorMessage}"))),
    };
    return new UnprocessableEntityObjectResult(problem) { ContentTypes = { "application/problem+json" } };
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<StoreDbContext>("database");

var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://127.0.0.1:4200", "http://localhost:4200"];
builder.Services.AddCors(o =>
{
    o.AddDefaultPolicy(p => p
        .WithOrigins(corsOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod()
        .WithExposedHeaders("WWW-Authenticate", "Content-Disposition", "Mcp-Session-Id"));

    // Anonymous, read-only registry feeds: VS Code fetches the MCP gallery from its renderer (origin
    // vscode-file://vscode-app), so any origin may read them; no credentials are allowed.
    o.AddPolicy(RegistryControllerBase.CorsPolicy, p => p.AllowAnyOrigin().AllowAnyHeader().WithMethods("GET"));

    // Discovery, registration, token and revocation endpoints are called by browser-based MCP clients; they use no
    // cookies, so any origin may call them.
    o.AddPolicy(OAuthController.PublicCorsPolicy, p => p.AllowAnyOrigin().AllowAnyHeader().WithMethods("GET", "POST"));
});

var permitPerMinute = builder.Configuration.GetValue("RateLimiting:PermitPerMinute", 600);
var authPermitPerMinute = builder.Configuration.GetValue("RateLimiting:AuthPermitPerMinute", 30);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permitPerMinute, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermitPerMinute, Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

// ---- Database ------------------------------------------------------------------------------
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync();
}

if (args.Contains("--migrate-only"))
{
    return;
}

var authProviders = app.Services.GetRequiredService<AuthProviderRegistry>();
var devIdpEnabled = authProviders.Dev is not null;
if (devIdpEnabled)
{
    app.Logger.LogWarning("The built-in development identity provider is enabled at /dev-idp. Never use it in production.");
}

// ---- Pipeline ------------------------------------------------------------------------------
app.UseForwardedHeaders();
app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.Use((context, next) => GatewayProxy.ResolveUpstreamAsync(context, () => next(context)));

app.MapOpenApi();
app.MapScalarApiReference("/docs", o => o.WithTitle("MCP Store API"));
app.MapHealthChecks("/health/ready");
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" })).ExcludeFromDescription();
app.MapGet("/api/health", (AuthProviderRegistry providers) => Results.Ok(new
{
    status = "ok",
    auth_mode = providers.Primary.IsDev ? "dev" : "oidc",
    issuer = providers.Primary.Issuer,
    auth_providers = providers.All.Select(p => p.Name).ToArray(),
})).WithTags("meta");

var controllers = app.MapControllers();
app.MapMcp("/mcp").RequireAuthorization().WithTags("mcp");
app.MapMcp(McpSetup.SavedPath).RequireAuthorization().WithTags("mcp");
app.MapMcp("/gateway/{slug}/mcp").RequireAuthorization().WithMetadata(new GatewayProxy.EndpointMarker()).WithTags("gateway");
if (!app.Services.GetRequiredService<IOptions<OAuthServerOptions>>().Value.Enabled)
{
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/oauth", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next();
    });
}

if (!devIdpEnabled)
{
    // The dev IdP controller is part of the assembly; hide it unless the dev provider is enabled.
    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/dev-idp", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next();
    });
}

await app.RunAsync();

/// <summary>Entry point (public for WebApplicationFactory).</summary>
public partial class Program;
