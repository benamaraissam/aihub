using McpStore.Application.Abstractions;
using McpStore.Application.Auth;
using McpStore.Application.Interfaces;
using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace McpStore.Application.Services;

/// <summary>
/// Upserts users keyed by issuer + subject (the <c>oid</c> for Entra ID, see <see cref="IdentityPrincipal.Subject"/>);
/// roles stay authoritative at the identity provider.
/// Runs on every authenticated request, so it only writes when the profile changed or the
/// last-seen timestamp is older than <see cref="LastLoginTouchInterval"/>.
/// </summary>
public sealed partial class UserProvisioningService(IStoreDbContext db, TimeProvider clock, ILogger<UserProvisioningService>? logger = null) : IUserProvisioningService
{
    /// <summary>How stale <see cref="UserEntity.LastLoginAt"/> may be before a request refreshes it.</summary>
    public static readonly TimeSpan LastLoginTouchInterval = TimeSpan.FromMinutes(5);

    public async Task<UserEntity> UpsertAsync(IdentityPrincipal principal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var now = clock.GetUtcNow();
        var user = await db.Users.FirstOrDefaultAsync(
            u => u.Issuer == principal.Issuer && u.Subject == principal.Subject, cancellationToken);
        var moved = false;
        if (user is null && (principal.LegacySubject is not null || principal.LegacyIssuer is not null))
        {
            // An Entra ID account created before the store keyed them by provider issuer + 'oid': by its token issuer
            // (v1 tokens) and/or its former per-application 'sub'. Keep it, keyed the current way from now on.
            foreach (var (issuer, subject) in FormerKeys(principal))
            {
                user = await db.Users.FirstOrDefaultAsync(u => u.Issuer == issuer && u.Subject == subject, cancellationToken);
                if (user is not null)
                {
                    LogMovedToObjectId(logger ?? NullLogger<UserProvisioningService>.Instance, user.Id, issuer, principal.Issuer);
                    user.Issuer = principal.Issuer;
                    user.Subject = principal.Subject;
                    moved = true;
                    break;
                }
            }
        }

        if (user is null)
        {
            user = new UserEntity
            {
                Issuer = principal.Issuer,
                Subject = principal.Subject,
                Username = principal.Username,
                DisplayName = principal.DisplayName,
                Email = principal.Email,
                IsAdmin = principal.IsAdmin,
                CreatedAt = now,
                LastLoginAt = now,
            };
            db.Users.Add(user);
        }
        else if (!Apply(user, principal, now) && !moved)
        {
            return user;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two concurrent first requests of the same user: the other one won, reload it.
            var existing = await db.Users.AsNoTracking().FirstAsync(
                u => u.Issuer == principal.Issuer && u.Subject == principal.Subject, cancellationToken);
            return existing;
        }

        return user;
    }

    /// <summary>Copies the provider's view of the user onto the entity; returns whether anything needs saving.</summary>
    private static bool Apply(UserEntity user, IdentityPrincipal principal, DateTimeOffset now)
    {
        var changed = false;
        if (user.Username != principal.Username)
        {
            user.Username = principal.Username;
            changed = true;
        }

        if (principal.DisplayName is not null && user.DisplayName != principal.DisplayName)
        {
            user.DisplayName = principal.DisplayName;
            changed = true;
        }

        if (principal.Email is not null && user.Email != principal.Email)
        {
            user.Email = principal.Email;
            changed = true;
        }

        if (user.IsAdmin != principal.IsAdmin)
        {
            user.IsAdmin = principal.IsAdmin;
            changed = true;
        }

        if (changed || now - user.LastLoginAt >= LastLoginTouchInterval)
        {
            user.LastLoginAt = now;
            changed = true;
        }

        return changed;
    }

    /// <summary>Keys an Entra ID account may have been created with, most specific first.</summary>
    private static IEnumerable<(string Issuer, string Subject)> FormerKeys(IdentityPrincipal principal)
    {
        if (principal.LegacyIssuer is { } legacyIssuer)
        {
            yield return (legacyIssuer, principal.Subject);
        }

        if (principal.LegacySubject is { } legacySubject)
        {
            yield return (principal.Issuer, legacySubject);
            if (principal.LegacyIssuer is { } issuer)
            {
                yield return (issuer, legacySubject);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Account {UserId} found by its former key at {FormerIssuer} and now keyed by the provider issuer {Issuer} and the Entra object id (oid)")]
    private static partial void LogMovedToObjectId(ILogger logger, Guid userId, string formerIssuer, string issuer);
}
