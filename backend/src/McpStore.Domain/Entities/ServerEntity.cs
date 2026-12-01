using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using McpStore.Domain.ValueObjects;

namespace McpStore.Domain.Entities;

/// <summary>An MCP server listed in the registry.</summary>
public class ServerEntity : EntityBase
{
    /// <summary>Reverse-DNS name as in the official MCP registry, e.g. <c>io.github.acme/weather</c>.</summary>
    public required string Name { get; set; }

    public required string Slug { get; set; }

    public required string Title { get; set; }

    public required string Summary { get; set; }

    public string Readme { get; set; } = string.Empty;

    public string? IconUrl { get; set; }

    /// <summary>Uploaded icon (<see cref="CatalogIconEntity"/>); takes precedence over <see cref="IconUrl"/>.</summary>
    public Guid? IconId { get; set; }

    public string? Homepage { get; set; }

    public string? RepositoryUrl { get; set; }

    public string? License { get; set; }

    public List<string> Tags { get; private set; } = [];

    /// <summary>Denormalised <c>|tag|tag|</c> column used for SQL filtering.</summary>
    public string TagIndex { get; private set; } = "|";

    public Guid? CategoryId { get; set; }

    public CategoryEntity? Category { get; set; }

    public Guid OwnerId { get; set; }

    public UserEntity? Owner { get; set; }

    public AuthType AuthType { get; set; } = AuthType.None;

    /// <summary>RFC 9728 metadata declared by the publisher of a remote OAuth server.</summary>
    public OAuthResourceMetadata? OAuthMetadata { get; set; }

    /// <summary>Public entries are listed for everyone once approved; private ones only for the owner, shares and admins.</summary>
    public Visibility Visibility { get; set; } = Visibility.Public;

    public PublicationStatus Status { get; set; } = PublicationStatus.Pending;

    public string? ModerationNote { get; set; }

    public bool IsFeatured { get; set; }

    public bool IsVerified { get; set; }

    /// <summary>The store hosts (stdio) or wraps (remote) this server at <c>/gateway/{slug}/mcp</c>.</summary>
    public bool GatewayEnabled { get; set; }

    /// <summary>Gateway environment (stdio) or HTTP headers (remote), encrypted at rest.</summary>
    public string? GatewaySecretsProtected { get; set; }

    /// <summary>How the store authenticates to the remote server (proxy and connection test).</summary>
    public RemoteConnectionSettings? Connection { get; set; }

    /// <summary>Encrypted shared secrets of <see cref="Connection"/>: <c>api_key</c>, <c>client_secret</c>.</summary>
    public string? ConnectionSecretsProtected { get; set; }

    public int InstallCount { get; set; }

    public double RatingAvg { get; set; }

    public int RatingCount { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ServerVersionEntity> Versions { get; } = new List<ServerVersionEntity>();

    public ICollection<ReviewEntity> Reviews { get; } = new List<ReviewEntity>();

    public void SetTags(IEnumerable<string>? tags)
    {
        Tags = Naming.CleanTags(tags);
        TagIndex = Naming.TagIndex(Tags);
    }

    /// <summary>Latest version (flagged), falling back to the most recent one.</summary>
    public ServerVersionEntity? LatestVersion =>
        Versions.FirstOrDefault(v => v.IsLatest) ?? Versions.OrderByDescending(v => v.CreatedAt).FirstOrDefault();

    /// <summary>Adds a version and makes it the latest one.</summary>
    public void AddVersion(ServerVersionEntity version)
    {
        ArgumentNullException.ThrowIfNull(version);
        foreach (var existing in Versions)
        {
            existing.IsLatest = false;
        }

        version.IsLatest = true;
        version.ServerId = Id;
        Versions.Add(version);
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>Recomputes the aggregate rating from the given review scores.</summary>
    public void ApplyRatings(IReadOnlyCollection<int> ratings)
    {
        ArgumentNullException.ThrowIfNull(ratings);
        RatingCount = ratings.Count;
        RatingAvg = ratings.Count == 0 ? 0 : Math.Round(ratings.Average(), 2);
    }
}
