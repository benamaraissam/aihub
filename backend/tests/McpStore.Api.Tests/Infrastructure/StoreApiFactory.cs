using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Hosting;
using McpStore.Api.Tests.Infrastructure.DemoData;
using McpStore.Application.Abstractions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

[assembly: AssemblyFixture(typeof(McpStore.Api.Tests.Infrastructure.StoreApiFactory))]

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>
/// One API host for the whole test assembly (like the reference implementation's session fixture): SQLite file
/// database, temporary data directory, dev IdP, demo data seeded.
/// </summary>
public sealed class StoreApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string PublicUrl = "http://127.0.0.1:5080";

    private readonly Dictionary<string, string> _tokens = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lock = new(1, 1);

    public const string DevOpsWebhookSecret = "test-hook-secret";

    /// <summary>Stands in for Azure DevOps.</summary>
    public FakeAzureDevOps DevOps { get; } = new();

    /// <summary>The app's log events.</summary>
    public LogSink Logs { get; } = new();

    /// <summary>Stands in for the web sites serving OAuth client metadata documents.</summary>
    public FakeClientMetadataDocuments ClientMetadata { get; } = new();

    public string DataDirectory { get; } = Path.Combine(Path.GetTempPath(), "mcp-store-tests-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(DataDirectory);
        builder.UseEnvironment("Testing");
        builder.UseSetting("Store:PublicUrl", PublicUrl);
        builder.UseSetting("Store:FrontendUrl", "http://127.0.0.1:4200");
        builder.UseSetting("Store:DataDirectory", DataDirectory);
        builder.UseSetting("AuthProviders:Dev:Enabled", "true");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Store", $"Data Source={Path.Combine(DataDirectory, "test.db")}");
        builder.UseSetting("RateLimiting:PermitPerMinute", "100000");
        builder.UseSetting("RateLimiting:AuthPermitPerMinute", "100000");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
        // On-Behalf-Of and bearer diagnostics are checked by tests (captured by Logs).
        builder.UseSetting("Serilog:MinimumLevel:Override:McpStore.Application.Services.ConnectionCredentials", "Information");
        builder.UseSetting("Serilog:MinimumLevel:Override:McpStore.Api.OAuth.UpstreamIdentity", "Information");
        builder.UseSetting("Serilog:MinimumLevel:Override:McpStore.Api.Authentication", "Information");
        builder.UseSetting("AzureDevOps:WebhookSecret", DevOpsWebhookSecret);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<Serilog.Core.ILogEventSink>(Logs);
            services.AddScoped<IDatabaseSeeder, DemoDataSeeder>();
            services.Replace(ServiceDescriptor.Singleton<IAzureDevOpsClient>(DevOps));
            services.Replace(ServiceDescriptor.Singleton<IClientMetadataDocumentFetcher>(ClientMetadata));
        });
    }

    public ValueTask InitializeAsync()
    {
        _ = Server; // start the host
        return ValueTask.CompletedTask;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _lock.Dispose();
        TestDirectory.Delete(DataDirectory);
    }

    public HttpClient Anonymous() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri(PublicUrl),
    });

    /// <summary>Client authenticated as a dev IdP demo user (token cached per user).</summary>
    public async Task<HttpClient> As(string username)
    {
        var client = Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenFor(username));
        return client;
    }

    public async Task<string> TokenFor(string username)
    {
        await _lock.WaitAsync();
        try
        {
            if (!_tokens.TryGetValue(username, out var token))
            {
                token = (await LoginAsync(username, username)).GetProperty("access_token").GetString()!;
                _tokens[username] = token;
            }

            return token;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Runs Authorization Code + PKCE against the dev IdP and returns the token response.</summary>
    public async Task<JsonElement> LoginAsync(string username, string password, string scope = "openid profile email mcp-store-api offline_access")
    {
        using var client = Anonymous();
        var (verifier, challenge) = Pkce.Create();
        const string redirect = "http://127.0.0.1:4200/auth/callback";
        var form = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = "mcp-store-web",
            ["redirect_uri"] = redirect,
            ["scope"] = scope,
            ["state"] = "s",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["username"] = username,
            ["password"] = password,
        };
        using var authorize = await client.PostAsync(new Uri("/dev-idp/authorize", UriKind.Relative), new FormUrlEncodedContent(form));
        if (authorize.StatusCode != HttpStatusCode.Redirect)
        {
            throw new InvalidOperationException($"authorize failed: {(int)authorize.StatusCode} {await authorize.Content.ReadAsStringAsync()}");
        }

        var code = HttpUtility.ParseQueryString(authorize.Headers.Location!.Query)["code"]!;
        using var token = await client.PostAsync(new Uri("/dev-idp/token", UriKind.Relative), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["client_id"] = "mcp-store-web",
            ["code_verifier"] = verifier,
        }));
        token.EnsureSuccessStatusCode();
        return await token.Content.ReadFromJsonAsync<JsonElement>();
    }
}

/// <summary>PKCE helpers.</summary>
public static class Pkce
{
    public static (string Verifier, string Challenge) Create()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
