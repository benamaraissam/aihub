using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace McpStore.Application.OAuth;

/// <summary>Administration of the client applications of the authorization server (admin role required by the API).</summary>
public interface IOAuthClientAdminService
{
    Task<IReadOnlyList<OAuthClientDto>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates a client by hand; a confidential one gets a secret, returned only by this call.</summary>
    Task<OAuthClientCreatedDto> CreateAsync(OAuthClientCreateRequest request, CancellationToken cancellationToken = default);

    /// <summary>Approves (<c>active</c>) or blocks a client. Blocking stops its tokens at once; unblocking restores them.</summary>
    Task<OAuthClientDto> SetStatusAsync(Guid id, OAuthClientStatus status, CancellationToken cancellationToken = default);

    /// <summary>Signs every user out of the client (revokes its grants). Returns how many were active.</summary>
    Task<int> RevokeGrantsAsync(Guid id, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

internal sealed partial class OAuthClientAdminService(
    IStoreDbContext db,
    ICurrentUser currentUser,
    TimeProvider clock,
    ILogger<OAuthClientAdminService> logger) : IOAuthClientAdminService
{
    private const string SecretPrefix = "mcps_secret_";

    public async Task<IReadOnlyList<OAuthClientDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow();
        var rows = await db.OAuthClients.AsNoTracking()
            .Select(c => new { Client = c, Active = c.Grants.Count(g => g.RevokedAt == null && g.ExpiresAt > now) })
            .ToListAsync(cancellationToken);
        return rows
            .OrderBy(r => r.Client.Status == OAuthClientStatus.Pending ? 0 : 1)
            .ThenByDescending(r => r.Client.LastUsedAt ?? r.Client.CreatedAt)
            .Select(r => ToDto(r.Client, r.Active))
            .ToList();
    }

    public async Task<OAuthClientCreatedDto> CreateAsync(OAuthClientCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invalid = request.RedirectUris.Where(u => RedirectUriPolicy.Classify(u, []) == RedirectUriTrust.Invalid).ToList();
        if (invalid.Count > 0 || request.RedirectUris.Count > OAuthClientEntity.MaxRedirectUris)
        {
            throw new ValidationException("Invalid redirect URIs", new Dictionary<string, string[]>
            {
                ["redirect_uris"] = invalid.Count > 0
                    ? invalid.Select(u => $"'{u}': use https, http on a loopback address, or a private-use scheme (no fragment)").ToArray()
                    : [$"At most {OAuthClientEntity.MaxRedirectUris} redirect URIs"],
            });
        }

        var secret = request.Confidential ? SecureTokens.Create(SecretPrefix) : null;
        var client = new OAuthClientEntity
        {
            ClientId = SecureTokens.Create(OAuthClientRegistry.ClientIdPrefix)[..(OAuthClientRegistry.ClientIdPrefix.Length + 22)],
            Name = request.Name.Trim(),
            Kind = OAuthClientKind.Manual,
            Status = OAuthClientStatus.Active,
            RedirectUris = request.RedirectUris.Select(u => u.Trim()).Distinct(StringComparer.Ordinal).ToList(),
            SecretHash = secret is null ? null : SecureTokens.Hash(secret),
            CreatedById = currentUser.UserId,
            CreatedAt = clock.GetUtcNow(),
        };
        db.OAuthClients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        LogClientCreated(logger, client.ClientId, client.Name, client.IsConfidential);
        return new OAuthClientCreatedDto { Client = ToDto(client, 0), ClientSecret = secret };
    }

    public async Task<OAuthClientDto> SetStatusAsync(Guid id, OAuthClientStatus status, CancellationToken cancellationToken = default)
    {
        var client = await FindAsync(id, cancellationToken);
        client.Status = status;
        await db.SaveChangesAsync(cancellationToken);
        LogStatusChanged(logger, client.ClientId, status);
        var now = clock.GetUtcNow();
        return ToDto(client, await db.OAuthGrants.CountAsync(g => g.OAuthClientId == id && g.RevokedAt == null && g.ExpiresAt > now, cancellationToken));
    }

    public async Task<int> RevokeGrantsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var client = await FindAsync(id, cancellationToken);
        var now = clock.GetUtcNow();
        var revoked = await db.OAuthGrants
            .Where(g => g.OAuthClientId == id && g.RevokedAt == null && g.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, "revoked by an administrator"), cancellationToken);
        LogGrantsRevoked(logger, client.ClientId, revoked);
        return revoked;
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var client = await FindAsync(id, cancellationToken);
        db.OAuthClients.Remove(client);
        await db.SaveChangesAsync(cancellationToken);
        LogClientDeleted(logger, client.ClientId);
    }

    private async Task<OAuthClientEntity> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.OAuthClients.FirstOrDefaultAsync(c => c.Id == id, cancellationToken)
        ?? throw new NotFoundException("OAuth client not found");

    private static OAuthClientDto ToDto(OAuthClientEntity c, int activeGrants) => new()
    {
        Id = c.Id,
        ClientId = c.ClientId,
        Name = c.Name,
        Kind = c.Kind,
        Status = c.Status,
        RedirectUris = c.RedirectUris,
        Confidential = c.IsConfidential,
        ClientUri = c.ClientUri,
        LogoUri = c.LogoUri,
        SoftwareId = c.SoftwareId,
        SoftwareVersion = c.SoftwareVersion,
        CreatedAt = c.CreatedAt,
        LastUsedAt = c.LastUsedAt,
        ActiveGrants = activeGrants,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "OAuth client {ClientId} ({Name}) created by an administrator (confidential: {Confidential})")]
    private static partial void LogClientCreated(ILogger logger, string clientId, string name, bool confidential);

    [LoggerMessage(Level = LogLevel.Information, Message = "OAuth client {ClientId} set to {Status}")]
    private static partial void LogStatusChanged(ILogger logger, string clientId, OAuthClientStatus status);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} grants of OAuth client {ClientId} revoked by an administrator")]
    private static partial void LogGrantsRevoked(ILogger logger, string clientId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "OAuth client {ClientId} deleted")]
    private static partial void LogClientDeleted(ILogger logger, string clientId);
}
