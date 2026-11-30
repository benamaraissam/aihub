using McpStore.Application.Abstractions;
using McpStore.Application.Auth;
using McpStore.Application.Interfaces;
using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Application.Services;

/// <summary>Upserts users keyed by issuer + subject; roles stay authoritative at the identity provider.</summary>
public sealed class UserProvisioningService(IStoreDbContext db, TimeProvider clock) : IUserProvisioningService
{
    public async Task<UserEntity> UpsertAsync(IdentityPrincipal principal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var now = clock.GetUtcNow();
        var user = await db.Users.FirstOrDefaultAsync(
            u => u.Issuer == principal.Issuer && u.Subject == principal.Subject, cancellationToken);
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
        else
        {
            user.Username = principal.Username;
            user.DisplayName = principal.DisplayName ?? user.DisplayName;
            user.Email = principal.Email ?? user.Email;
            user.IsAdmin = principal.IsAdmin;
            user.LastLoginAt = now;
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
}
