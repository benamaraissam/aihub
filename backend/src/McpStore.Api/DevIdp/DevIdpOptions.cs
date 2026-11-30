namespace McpStore.Api.DevIdp;

/// <summary>A demo account of the development identity provider.</summary>
public sealed class DevIdpUser
{
    public required string Username { get; set; }

    public required string Password { get; set; }

    public required string Subject { get; set; }

    public required string Name { get; set; }

    public required string Email { get; set; }

    public IList<string> Roles { get; } = new List<string>();
}

/// <summary><c>DevIdp</c> configuration section (only used when <c>Auth:Mode = Dev</c>).</summary>
public sealed class DevIdpOptions
{
    public const string SectionName = "DevIdp";

    /// <summary>PEM private key; when empty a key is generated and persisted under the data directory.</summary>
    public string? SigningKeyPem { get; set; }

    public int AccessTokenLifetimeSeconds { get; set; } = 3600;

    public int RefreshTokenLifetimeDays { get; set; } = 30;

    /// <summary>Demo accounts; defaults to admin/alice/bob when empty.</summary>
    public IList<DevIdpUser> Users { get; } = new List<DevIdpUser>();

    public static IReadOnlyList<DevIdpUser> DefaultUsers()
    {
        var admin = new DevIdpUser { Username = "admin", Password = "admin", Subject = "10000000-0000-0000-0000-000000000001", Name = "Ada Admin", Email = "admin@example.com" };
        admin.Roles.Add("admin");
        var alice = new DevIdpUser { Username = "alice", Password = "alice", Subject = "10000000-0000-0000-0000-000000000002", Name = "Alice Publisher", Email = "alice@example.com" };
        alice.Roles.Add("publisher");
        var bob = new DevIdpUser { Username = "bob", Password = "bob", Subject = "10000000-0000-0000-0000-000000000003", Name = "Bob Developer", Email = "bob@example.com" };
        return [admin, alice, bob];
    }
}
