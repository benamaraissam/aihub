using McpStore.Application.Auth;
using McpStore.Application.DTOs;
using McpStore.Domain.Entities;

namespace McpStore.Application.Interfaces;

/// <summary>Creates or refreshes the store user behind an authenticated principal.</summary>
public interface IUserProvisioningService
{
    Task<UserEntity> UpsertAsync(IdentityPrincipal principal, CancellationToken cancellationToken = default);
}

/// <summary>Personal access tokens (<c>mcps_…</c>).</summary>
public interface IAccessTokenService
{
    Task<IReadOnlyList<ApiTokenDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<ApiTokenCreatedDto> CreateAsync(Guid userId, ApiTokenCreateRequest request, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid userId, Guid tokenId, CancellationToken cancellationToken = default);

    /// <summary>Resolves a raw token; returns <c>null</c> when unknown, expired or orphaned.</summary>
    Task<(UserEntity User, ApiTokenEntity Token)?> ValidateAsync(string rawToken, CancellationToken cancellationToken = default);
}
