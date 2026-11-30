using McpStore.Domain.Entities;

namespace McpStore.Application.DTOs;

/// <summary>Entity → DTO projections (explicit, so the public contract is visible in one place).</summary>
public static partial class Mapping
{
    public static UserDto ToDto(this UserEntity user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new UserDto
        {
            Id = user.Id,
            Username = user.Username,
            DisplayName = user.DisplayName,
            Email = user.Email,
            AvatarUrl = user.AvatarUrl,
            IsAdmin = user.IsAdmin,
            CreatedAt = user.CreatedAt,
        };
    }

    public static ApiTokenDto ToDto(this ApiTokenEntity token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return new ApiTokenDto
        {
            Id = token.Id,
            Name = token.Name,
            Prefix = token.DisplayPrefix,
            Scopes = token.Scopes,
            CreatedAt = token.CreatedAt,
            ExpiresAt = token.ExpiresAt,
            LastUsedAt = token.LastUsedAt,
        };
    }
}
