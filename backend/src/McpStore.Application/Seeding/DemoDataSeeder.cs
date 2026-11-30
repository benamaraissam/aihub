using System.Text;
using McpStore.Application.Abstractions;
using McpStore.Application.Options;
using McpStore.Application.Services;
using McpStore.Application.Skills;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using McpStore.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Seeding;

/// <summary>Seeds demo data so a fresh store is not empty.</summary>
public interface IDemoDataSeeder
{
    /// <summary>Seeds categories, users, skills and servers when the database has no category yet.</summary>
    Task SeedAsync(CancellationToken cancellationToken = default);
}

internal sealed class DemoDataSeeder(
    IStoreDbContext db,
    IOptions<StoreOptions> storeOptions,
    IOptions<AuthOptions> authOptions,
    TimeProvider clock) : IDemoDataSeeder
{
    private static readonly (string Slug, string Name, string Description, string Icon)[] Categories =
    [
        ("developer-tools", "Developer Tools", "Code, repositories, CI/CD", "code"),
        ("data", "Data & Databases", "SQL, warehouses, analytics", "database"),
        ("productivity", "Productivity", "Docs, calendars, tasks", "calendar"),
        ("communication", "Communication", "Chat, email, notifications", "message-square"),
        ("cloud", "Cloud & DevOps", "Infrastructure, deployments", "cloud"),
        ("ai", "AI & Search", "Models, retrieval, web search", "sparkles"),
        ("finance", "Finance", "Payments, accounting", "wallet"),
        ("security", "Security & Identity", "IAM, secrets, scanning", "shield"),
    ];

    private static readonly Dictionary<string, int> SkillInstalls = new(StringComparer.Ordinal)
    {
        ["pdf-processing"] = 3120,
        ["release-notes-writer"] = 1540,
        ["sql-query-review"] = 870,
    };

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (await db.Categories.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        var cats = Categories.ToDictionary(
            c => c.Slug,
            c => new CategoryEntity { Slug = c.Slug, Name = c.Name, Description = c.Description, Icon = c.Icon, CreatedAt = now },
            StringComparer.Ordinal);
        db.Categories.AddRange(cats.Values);

        // Demo accounts belong to the dev issuer when it is enabled, otherwise to the primary provider.
        var providers = authOptions.Value.ResolveProviders(storeOptions.Value);
        var issuer = (providers.FirstOrDefault(p => p.IsDev) ?? providers[0]).Issuer;
        var users = await EnsureUsersAsync(issuer, now, cancellationToken);

        foreach (var (name, files) in DemoSkills.All)
        {
            var parsed = SkillPackageParser.Parse(
                files.ToDictionary(kv => kv.Key, kv => Encoding.UTF8.GetBytes(kv.Value), StringComparer.Ordinal),
                1 << 20,
                5 << 20);
            var skill = new SkillEntity
            {
                Name = parsed.Name,
                Description = parsed.Description,
                License = parsed.License,
                Category = cats[name.Contains("pdf", StringComparison.Ordinal) || name.Contains("release", StringComparison.Ordinal) ? "productivity" : "data"],
                OwnerId = name.Contains("release", StringComparison.Ordinal) ? users["alice"].Id : users["admin"].Id,
                Status = PublicationStatus.Approved,
                IsFeatured = true,
                InstallCount = SkillInstalls[name],
                CreatedAt = now,
                UpdatedAt = now,
            };
            skill.SetTags(name.Split('-').Take(3));
            var version = parsed.Frontmatter["metadata"]?["version"]?.ToString() ?? "1.0.0";
            skill.AddVersion(SkillService.BuildVersion(parsed, version, null, now));
            db.Skills.Add(skill);
        }

        foreach (var spec in Servers(users, cats))
        {
            spec.Server.CreatedAt = now;
            spec.Server.UpdatedAt = now;
            spec.Version.CreatedAt = now;
            spec.Server.AddVersion(spec.Version);
            db.Servers.Add(spec.Server);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Dictionary<string, UserEntity>> EnsureUsersAsync(string issuer, DateTimeOffset now, CancellationToken ct)
    {
        (string Username, string Subject, string Display, bool Admin)[] specs =
        [
            ("admin", "10000000-0000-0000-0000-000000000001", "Ada Admin", true),
            ("alice", "10000000-0000-0000-0000-000000000002", "Alice Publisher", false),
            ("bob", "10000000-0000-0000-0000-000000000003", "Bob Developer", false),
        ];
        var result = new Dictionary<string, UserEntity>(StringComparer.Ordinal);
        foreach (var s in specs)
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Issuer == issuer && u.Subject == s.Subject, ct);
            if (user is null)
            {
                user = new UserEntity
                {
                    Issuer = issuer,
                    Subject = s.Subject,
                    Username = s.Username,
                    DisplayName = s.Display,
                    Email = $"{s.Username}@example.com",
                    IsAdmin = s.Admin,
                    CreatedAt = now,
                    LastLoginAt = now,
                };
                db.Users.Add(user);
            }

            result[s.Username] = user;
        }

        return result;
    }

    private static ToolDefinition Tool(string name, string description) => new() { Name = name, Description = description };

    private static ServerEntity Server(
        string name, string title, string summary, string readme, string[] tags, CategoryEntity category, UserEntity owner,
        AuthType auth, int installs, double rating, int ratingCount, string license)
    {
        var s = new ServerEntity
        {
            Name = name,
            Slug = Naming.ServerSlug(name),
            Title = title,
            Summary = summary,
            Readme = readme,
            Category = category,
            OwnerId = owner.Id,
            AuthType = auth,
            Status = PublicationStatus.Approved,
            InstallCount = installs,
            RatingAvg = rating,
            RatingCount = ratingCount,
            License = license,
        };
        s.SetTags(tags);
        return s;
    }

    private static IEnumerable<(ServerEntity Server, ServerVersionEntity Version)> Servers(
        Dictionary<string, UserEntity> u, Dictionary<string, CategoryEntity> c)
    {
        var filesystem = Server(
            "io.github.modelcontextprotocol/filesystem", "Filesystem",
            "Secure file operations with configurable access controls: read, write, search and edit files in allowed directories.",
            "# Filesystem MCP server\n\nExposes `read_file`, `write_file`, `list_directory`, `search_files` and more.\n\n## Security\nOnly directories passed as arguments are accessible.",
            ["files", "local", "official"], c["developer-tools"], u["admin"], AuthType.None, 12840, 4.8, 312, "MIT");
        filesystem.IsFeatured = true;
        filesystem.IsVerified = true;
        filesystem.RepositoryUrl = "https://github.com/modelcontextprotocol/servers";
        yield return (filesystem, new ServerVersionEntity
        {
            Version = "2025.8.21",
            Transport = TransportType.Stdio,
            RegistryType = PackageRegistry.Npm,
            PackageIdentifier = "@modelcontextprotocol/server-filesystem",
            RuntimeHint = "npx",
            RunArgs = ["/Users/me/projects"],
            Tools =
            [
                Tool("read_file", "Read the complete contents of a file"),
                Tool("write_file", "Create or overwrite a file"),
                Tool("list_directory", "List files and directories"),
                Tool("search_files", "Recursively search for files matching a pattern"),
            ],
        });

        var github = Server(
            "io.github.github/github-mcp-server", "GitHub",
            "Official GitHub MCP server: repositories, issues, pull requests, code search and Actions, with OAuth 2.0 sign-in.",
            "# GitHub MCP Server\n\nRemote server hosted by GitHub. Authenticate with OAuth; tokens are scoped to your account.",
            ["git", "code-review", "issues", "official"], c["developer-tools"], u["admin"], AuthType.OAuth2, 9930, 4.7, 201, "MIT");
        github.IsFeatured = true;
        github.IsVerified = true;
        github.RepositoryUrl = "https://github.com/github/github-mcp-server";
        github.OAuthMetadata = new OAuthResourceMetadata
        {
            Resource = "https://api.githubcopilot.com/mcp/",
            AuthorizationServers = ["https://github.com/login/oauth"],
            ScopesSupported = ["repo", "read:org"],
        };
        yield return (github, new ServerVersionEntity
        {
            Version = "0.18.0",
            Transport = TransportType.StreamableHttp,
            RegistryType = PackageRegistry.Remote,
            RemoteUrl = "https://api.githubcopilot.com/mcp/",
            Tools =
            [
                Tool("list_issues", "List issues of a repository"),
                Tool("create_pull_request", "Open a pull request"),
                Tool("search_code", "Search code across GitHub"),
            ],
            BundledSkills = ["release-notes-writer"],
        });

        var postgres = Server(
            "io.github.acme/postgres-analyst", "Postgres Analyst",
            "Read-only SQL exploration for PostgreSQL with schema introspection, EXPLAIN plans and safe query execution.",
            "# Postgres Analyst\n\nSet `DATABASE_URL`. All queries run inside a read-only transaction.",
            ["sql", "postgres", "analytics"], c["data"], u["alice"], AuthType.ApiKey, 2210, 4.5, 58, "Apache-2.0");
        postgres.IsFeatured = true;
        yield return (postgres, new ServerVersionEntity
        {
            Version = "1.4.2",
            Transport = TransportType.Stdio,
            RegistryType = PackageRegistry.Pypi,
            PackageIdentifier = "mcp-postgres-analyst",
            RuntimeHint = "uvx",
            EnvVars = [new EnvVarDefinition { Name = "DATABASE_URL", Description = "PostgreSQL connection string", Required = true, Secret = true }],
            Tools =
            [
                Tool("list_schemas", "List database schemas"),
                Tool("describe_table", "Columns, indexes and constraints of a table"),
                Tool("run_query", "Execute a read-only SQL query"),
                Tool("explain", "EXPLAIN ANALYZE a query"),
            ],
            BundledSkills = ["sql-query-review"],
        });

        var slack = Server(
            "io.github.acme/slack-bridge", "Slack Bridge",
            "Send messages, search history and manage channels in Slack workspaces through a remote, OAuth-protected MCP endpoint.",
            "# Slack Bridge\n\nRemote MCP server. Sign in with your Slack workspace; scopes requested: channels:read, chat:write.",
            ["slack", "chat", "notifications"], c["communication"], u["alice"], AuthType.OAuth2, 1875, 4.2, 44, "MIT");
        slack.OAuthMetadata = new OAuthResourceMetadata
        {
            Resource = "https://mcp.slack-bridge.example.com/mcp",
            AuthorizationServers = ["https://slack.com"],
            ScopesSupported = ["channels:read", "chat:write"],
        };
        yield return (slack, new ServerVersionEntity
        {
            Version = "0.9.1",
            Transport = TransportType.StreamableHttp,
            RegistryType = PackageRegistry.Remote,
            RemoteUrl = "https://mcp.slack-bridge.example.com/mcp",
            Tools = [Tool("post_message", "Post a message to a channel"), Tool("search_messages", "Search messages")],
        });

        var pdf = Server(
            "io.github.acme/doc-pdf-tools", "PDF Toolkit",
            "Extract, merge, split and OCR PDF documents; ships with the pdf-processing skill for agents.",
            "# PDF Toolkit\n\nRuns locally in Docker. Pair it with the `pdf-processing` skill.",
            ["pdf", "documents", "ocr"], c["productivity"], u["alice"], AuthType.None, 980, 4.4, 21, "Apache-2.0");
        yield return (pdf, new ServerVersionEntity
        {
            Version = "2.0.0",
            Transport = TransportType.Stdio,
            RegistryType = PackageRegistry.Oci,
            PackageIdentifier = "ghcr.io/acme/mcp-pdf-toolkit:2.0.0",
            RuntimeHint = "docker",
            Tools = [Tool("extract_text", "Extract text from a PDF"), Tool("merge", "Merge PDFs")],
            BundledSkills = ["pdf-processing"],
        });

        var entra = Server(
            "io.github.acme/entra-identity", "Entra ID Directory",
            "Query users, groups and sign-in logs from Microsoft Entra ID (Azure AD) using delegated OAuth 2.0 permissions.",
            "# Entra ID Directory\n\nRemote server registered as a multi-tenant Entra application. Requires `User.Read.All`.",
            ["azure", "identity", "directory"], c["security"], u["admin"], AuthType.OAuth2, 640, 4.1, 12, "MIT");
        entra.IsVerified = true;
        entra.OAuthMetadata = new OAuthResourceMetadata
        {
            Resource = "https://mcp.entra.example.com/mcp",
            AuthorizationServers = ["https://login.microsoftonline.com/common/v2.0"],
            ScopesSupported = ["User.Read.All", "Group.Read.All"],
        };
        yield return (entra, new ServerVersionEntity
        {
            Version = "1.0.3",
            Transport = TransportType.StreamableHttp,
            RegistryType = PackageRegistry.Remote,
            RemoteUrl = "https://mcp.entra.example.com/mcp",
            Tools = [Tool("find_user", "Find a user by UPN or name"), Tool("list_groups", "List groups")],
        });

        var time = Server(
            "io.github.modelcontextprotocol/time", "Time & Timezones",
            "Current time and timezone conversions. Hosted by the store gateway: connect over Streamable HTTP, nothing to install.",
            "# Time server\n\nReference server from the MCP project (`mcp-server-time`). This instance is executed by the store gateway, so clients simply connect to the Streamable HTTP endpoint.",
            ["time", "timezone", "official", "hosted"], c["productivity"], u["admin"], AuthType.None, 1420, 4.6, 37, "MIT");
        time.IsVerified = true;
        time.IsFeatured = true;
        time.GatewayEnabled = true;
        time.RepositoryUrl = "https://github.com/modelcontextprotocol/servers";
        yield return (time, new ServerVersionEntity
        {
            Version = "2025.8.4",
            Transport = TransportType.Stdio,
            RegistryType = PackageRegistry.Pypi,
            PackageIdentifier = "mcp-server-time",
            RuntimeHint = "uvx",
            RunArgs = ["--local-timezone", "UTC"],
            Tools = [Tool("get_current_time", "Get current time in a specific timezone"), Tool("convert_time", "Convert time between timezones")],
        });

        var weather = Server(
            "io.github.bob/weather-now", "Weather Now",
            "Current conditions and 7-day forecasts for any city, powered by Open-Meteo. No API key required.",
            "# Weather Now\n\nA tiny example server.",
            ["weather", "example"], c["ai"], u["bob"], AuthType.None, 0, 0, 0, "MIT");
        weather.Status = PublicationStatus.Pending;
        yield return (weather, new ServerVersionEntity
        {
            Version = "0.1.0",
            Transport = TransportType.Stdio,
            RegistryType = PackageRegistry.Npm,
            PackageIdentifier = "@bob/mcp-weather-now",
            RuntimeHint = "npx",
            Tools = [Tool("current_weather", "Current weather for a city")],
        });
    }
}
