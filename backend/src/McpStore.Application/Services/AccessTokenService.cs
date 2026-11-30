using System.Security.Cryptography;
using System.Text;
using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Application.Services;

/// <summary>Issues and validates personal access tokens. Only SHA-256 hashes are persisted.</summary>
public sealed class AccessTokenService(IStoreDbContext db, TimeProvider clock) : IAccessTokenService
{
    public static string Hash(string rawToken)
    {
        ArgumentNullException.ThrowIfNull(rawToken);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
    }

    public static string Generate() =>
        ApiTokenEntity.Prefix + Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    public async Task<IReadOnlyList<ApiTokenDto>> ListAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var tokens = await db.ApiTokens.AsNoTracking()
            .Where(t => t.UserId == userId)
            .ToListAsync(cancellationToken);
        return tokens.OrderByDescending(t => t.CreatedAt).Select(t => t.ToDto()).ToList();
    }

    public async Task<ApiTokenCreatedDto> CreateAsync(Guid userId, ApiTokenCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 100)
        {
            throw new ValidationException("Token name must be 1-100 characters");
        }

        if (request.ExpiresInDays is < 1 or > 3650)
        {
            throw new ValidationException("expires_in_days must be between 1 and 3650");
        }

        var raw = Generate();
        var now = clock.GetUtcNow();
        var entity = new ApiTokenEntity
        {
            UserId = userId,
            Name = request.Name.Trim(),
            TokenHash = Hash(raw),
            DisplayPrefix = raw[..12],
            Scopes = request.Scopes.ToList(),
            CreatedAt = now,
            ExpiresAt = request.ExpiresInDays is { } days ? now.AddDays(days) : null,
        };
        db.ApiTokens.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        var dto = entity.ToDto();
        return new ApiTokenCreatedDto
        {
            Id = dto.Id,
            Name = dto.Name,
            Prefix = dto.Prefix,
            Scopes = dto.Scopes,
            CreatedAt = dto.CreatedAt,
            ExpiresAt = dto.ExpiresAt,
            LastUsedAt = dto.LastUsedAt,
            Token = raw,
        };
    }

    public async Task DeleteAsync(Guid userId, Guid tokenId, CancellationToken cancellationToken = default)
    {
        var token = await db.ApiTokens.FirstOrDefaultAsync(t => t.Id == tokenId && t.UserId == userId, cancellationToken)
            ?? throw new NotFoundException("Token not found");
        db.ApiTokens.Remove(token);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<(UserEntity User, ApiTokenEntity Token)?> ValidateAsync(string rawToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(rawToken) || !rawToken.StartsWith(ApiTokenEntity.Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var hash = Hash(rawToken);
        var token = await db.ApiTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        var now = clock.GetUtcNow();
        if (token?.User is null || token.IsExpired(now))
        {
            return null;
        }

        token.LastUsedAt = now;
        await db.SaveChangesAsync(cancellationToken);
        return (token.User, token);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
