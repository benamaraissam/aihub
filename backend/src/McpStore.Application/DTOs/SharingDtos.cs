using McpStore.Domain.Enums;

namespace McpStore.Application.DTOs;

/// <summary>A store-managed team.</summary>
public record TeamDto
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public required string Slug { get; init; }

    public string? Description { get; init; }

    public int MemberCount { get; init; }

    /// <summary>The caller belongs to this team.</summary>
    public bool IsMember { get; init; }
}

public sealed record TeamDetailDto : TeamDto
{
    public IReadOnlyList<UserDto> Members { get; init; } = [];
}

public sealed record TeamRequest
{
    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }
}

public sealed record TeamMemberRequest
{
    public Guid UserId { get; init; }
}

/// <summary>Access granted to a user or a team on a server or skill.</summary>
public sealed record ShareDto
{
    public Guid Id { get; init; }

    public ShareRole Role { get; init; }

    public UserDto? User { get; init; }

    public TeamDto? Team { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Grants (or changes) access for exactly one of <see cref="UserId"/> / <see cref="TeamId"/>.</summary>
public sealed record ShareRequest
{
    public Guid? UserId { get; init; }

    public Guid? TeamId { get; init; }

    public ShareRole Role { get; init; } = ShareRole.Viewer;
}
