using System.Diagnostics;
using System.Text.Json;
using McpStore.Api.Tests.Infrastructure;
using McpStore.Api.Tests.Infrastructure.DemoData;
using McpStore.Application.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace McpStore.Api.Tests;

/// <summary>Port of the reference <c>test_git_marketplace.py</c>, plus a real <c>git clone</c> over HTTP.</summary>
public sealed class GitMarketplaceTests(StoreApiFactory factory)
{
    [Fact]
    public async Task Smart_http_advertisement_and_dumb_fallbacks()
    {
        using var client = factory.Anonymous();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/marketplace.git/info/refs?service=git-upload-pack", UriKind.Relative));
        request.Headers.Add("Git-Protocol", "version=2");
        using var response = await client.SendAsync(request, HttpJson.Ct);
        response.EnsureSuccessStatusCode();
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/x-git-upload-pack-advertisement");
        var body = await response.Content.ReadAsStringAsync(HttpJson.Ct);
        (body.Contains("version 2", StringComparison.Ordinal) || body.Contains("git-upload-pack", StringComparison.Ordinal)).Should().BeTrue();
        (await (await client.Get("/marketplace.git/HEAD")).Content.ReadAsStringAsync(HttpJson.Ct)).Trim().Should().Be("ref: refs/heads/main");
        using var push = new HttpRequestMessage(HttpMethod.Get, new Uri("/marketplace.git/info/refs?service=git-receive-pack", UriKind.Relative));
        using var pushResponse = await client.SendAsync(push, HttpJson.Ct);
        ((int)pushResponse.StatusCode).Should().BeGreaterThanOrEqualTo(400, "the repository is read-only");
    }

    [Fact]
    public async Task Repository_tree_is_remote_only()
    {
        using var client = factory.Anonymous();
        var info = await client.GetJson("/api/marketplace/info");
        var repo = new Uri(info.GetProperty("git_file_uri").GetString()!).LocalPath;
        File.Exists(Path.Combine(repo, "HEAD")).Should().BeTrue();
        var tree = (await Git(null, "--git-dir", repo, "ls-tree", "-r", "--name-only", "HEAD")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        tree.Should().Contain(".claude-plugin/marketplace.json");
        using var doc = JsonDocument.Parse(await Git(null, "--git-dir", repo, "show", "HEAD:.claude-plugin/marketplace.json"));
        doc.RootElement.GetProperty("name").GetString().Should().Be("mcp-store");
        var plugins = doc.RootElement.GetProperty("plugins").EnumerateArray().ToList();
        plugins.Select(p => p.GetProperty("name").GetString()).Should().Contain(["io-github-github-github-mcp-server", "skill-pdf-processing"]).And.NotContain("io-github-acme-postgres-analyst");
        foreach (var p in plugins)
        {
            var source = p.GetProperty("source").GetString()!;
            source.Should().StartWith("./plugins/");
            tree.Should().Contain($"{source[2..]}/.claude-plugin/plugin.json");
            if (p.TryGetProperty("mcpServers", out var servers))
            {
                foreach (var block in servers.EnumerateObject())
                {
                    block.Value.GetProperty("type").GetString().Should().BeOneOf("http", "sse");
                    block.Value.GetProperty("url").GetString().Should().StartWith("http");
                }
            }
        }

        tree.Should().Contain(["plugins/skill-pdf-processing/skills/pdf-processing/SKILL.md", "plugins/io-github-github-github-mcp-server/.mcp.json"]);
    }

    [Fact]
    public async Task Git_clone_over_http_works_and_passes_claude_validation()
    {
        await using var live = new KestrelStoreFactory();
        live.UseKestrel(0);
        live.StartServer();
        var baseUrl = live.ClientOptions.BaseAddress.ToString().TrimEnd('/');
        var work = Directory.CreateTempSubdirectory("mcp-store-clone-").FullName;
        try
        {
            await Git(work, "clone", "-q", $"{baseUrl}/marketplace.git", "clone");
            var clone = Path.Combine(work, "clone");
            File.Exists(Path.Combine(clone, ".claude-plugin", "marketplace.json")).Should().BeTrue();
            File.Exists(Path.Combine(clone, "plugins", "skill-pdf-processing", "skills", "pdf-processing", "SKILL.md")).Should().BeTrue();

            // Optional: validate with the Claude Code CLI when explicitly requested (CI images usually lack it).
            if (Environment.GetEnvironmentVariable("MCP_STORE_VALIDATE_WITH_CLAUDE") == "1")
            {
                var psi = new ProcessStartInfo("claude", ["plugin", "validate", clone]) { RedirectStandardOutput = true, RedirectStandardError = true };
                using var process = Process.Start(psi)!;
                var output = await process.StandardOutput.ReadToEndAsync(HttpJson.Ct) + await process.StandardError.ReadToEndAsync(HttpJson.Ct);
                await process.WaitForExitAsync(HttpJson.Ct);
                process.ExitCode.Should().Be(0, output);
            }
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private static async Task<string> Git(string? cwd, params string[] args)
    {
        var psi = new ProcessStartInfo("git", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = cwd ?? Path.GetTempPath(),
        };
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync(HttpJson.Ct);
        var stderr = process.StandardError.ReadToEndAsync(HttpJson.Ct);
        await process.WaitForExitAsync(HttpJson.Ct);
        process.ExitCode.Should().Be(0, await stderr);
        return await stdout;
    }

    /// <summary>A second, Kestrel-hosted instance (real TCP socket) so the git CLI can talk to it.</summary>
    private sealed class KestrelStoreFactory : WebApplicationFactory<Program>
    {
        private readonly string _data = Directory.CreateTempSubdirectory("mcp-store-kestrel-").FullName;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Store:DataDirectory", _data);
            builder.UseSetting("AuthProviders:Dev:Enabled", "true");
            builder.UseSetting("Database:Provider", "Sqlite");
            builder.UseSetting("ConnectionStrings:Store", $"Data Source={Path.Combine(_data, "store.db")}");
            builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");
            builder.ConfigureTestServices(services => services.AddScoped<IDatabaseSeeder, DemoDataSeeder>());
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            try
            {
                Directory.Delete(_data, recursive: true);
            }
            catch (IOException)
            {
                // best effort
            }
        }
    }
}
