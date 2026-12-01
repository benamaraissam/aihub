using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Application.Access;

/// <summary>The caller as seen by access rules: user, admin flag and team memberships.</summary>
public sealed record Viewer(Guid? UserId, bool IsAdmin, IReadOnlyList<Guid> TeamIds)
{
    public static readonly Viewer Anonymous = new(null, false, []);
}

/// <summary>
/// Visibility and sharing rules for servers and skills.
/// <list type="bullet">
/// <item>Admins see and manage everything.</item>
/// <item>The owner manages their entry; a <see cref="ShareRole.Manager"/> share (user or team) also allows editing,
/// publishing versions and sharing; a <see cref="ShareRole.Viewer"/> share is read-only.</item>
/// <item>Public entries are visible to everyone once approved; private ones only through ownership or a share.</item>
/// </list>
/// </summary>
public static class CatalogAccess
{
    public static async Task<Viewer> ViewerAsync(this IStoreDbContext db, ICurrentUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsAuthenticated || user.UserId is not { } userId)
        {
            return Viewer.Anonymous;
        }

        var teams = await db.TeamMembers.Where(m => m.UserId == userId).Select(m => m.TeamId).ToListAsync(ct);
        return new Viewer(userId, user.IsAdmin, teams);
    }

    /// <summary>Catalogue listing: approved entries the viewer may see (public, owned, shared, or all for admins).</summary>
    public static IQueryable<ServerEntity> VisibleTo(this IQueryable<ServerEntity> query, IStoreDbContext db, Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(viewer);
        var approved = query.Where(s => s.Status == PublicationStatus.Approved);
        if (viewer.IsAdmin)
        {
            return approved;
        }

        if (viewer.UserId is not { } uid)
        {
            return approved.Where(s => s.Visibility == Visibility.Public);
        }

        var teams = viewer.TeamIds.ToList();
        return approved.Where(s => s.Visibility == Visibility.Public
            || s.OwnerId == uid
            || db.Shares.Any(sh => sh.ServerId == s.Id && (sh.UserId == uid || (sh.TeamId != null && teams.Contains(sh.TeamId.Value)))));
    }

    /// <inheritdoc cref="VisibleTo(IQueryable{ServerEntity}, IStoreDbContext, Viewer)"/>
    public static IQueryable<SkillEntity> VisibleTo(this IQueryable<SkillEntity> query, IStoreDbContext db, Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(viewer);
        var approved = query.Where(s => s.Status == PublicationStatus.Approved);
        if (viewer.IsAdmin)
        {
            return approved;
        }

        if (viewer.UserId is not { } uid)
        {
            return approved.Where(s => s.Visibility == Visibility.Public);
        }

        var teams = viewer.TeamIds.ToList();
        return approved.Where(s => s.Visibility == Visibility.Public
            || s.OwnerId == uid
            || db.Shares.Any(sh => sh.SkillId == s.Id && (sh.UserId == uid || (sh.TeamId != null && teams.Contains(sh.TeamId.Value)))));
    }

    /// <summary>Entries the viewer owns or manages through a share (dashboard "my publications").</summary>
    public static IQueryable<ServerEntity> ManagedBy(this IQueryable<ServerEntity> query, IStoreDbContext db, Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var uid = viewer.UserId ?? Guid.Empty;
        var teams = viewer.TeamIds.ToList();
        return query.Where(s => s.OwnerId == uid || db.Shares.Any(sh => sh.ServerId == s.Id && sh.Role == ShareRole.Manager
            && (sh.UserId == uid || (sh.TeamId != null && teams.Contains(sh.TeamId.Value)))));
    }

    /// <inheritdoc cref="ManagedBy(IQueryable{ServerEntity}, IStoreDbContext, Viewer)"/>
    public static IQueryable<SkillEntity> ManagedBy(this IQueryable<SkillEntity> query, IStoreDbContext db, Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var uid = viewer.UserId ?? Guid.Empty;
        var teams = viewer.TeamIds.ToList();
        return query.Where(s => s.OwnerId == uid || db.Shares.Any(sh => sh.SkillId == s.Id && sh.Role == ShareRole.Manager
            && (sh.UserId == uid || (sh.TeamId != null && teams.Contains(sh.TeamId.Value)))));
    }

    public static Task<AccessLevel> AccessAsync(this IStoreDbContext db, Viewer viewer, ServerEntity server, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(server);
        return LevelAsync(db, viewer, server.OwnerId, server.Visibility, server.Status, sh => sh.ServerId == server.Id, ct);
    }

    public static Task<AccessLevel> AccessAsync(this IStoreDbContext db, Viewer viewer, SkillEntity skill, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(skill);
        return LevelAsync(db, viewer, skill.OwnerId, skill.Visibility, skill.Status, sh => sh.SkillId == skill.Id, ct);
    }

    /// <summary>Throws <see cref="NotFoundException"/> (no existence leak) or <see cref="ForbiddenException"/> below <paramref name="required"/>.</summary>
    public static void Ensure(this AccessLevel level, AccessLevel required, string notFound)
    {
        if (level == AccessLevel.None)
        {
            throw new NotFoundException(notFound);
        }

        if (level < required)
        {
            throw new ForbiddenException(required switch
            {
                AccessLevel.Manager => "You need manage access to change this publication",
                AccessLevel.Owner => "Only the owner or an admin can do this",
                _ => "Access denied",
            });
        }
    }

    private static async Task<AccessLevel> LevelAsync(
        IStoreDbContext db,
        Viewer viewer,
        Guid ownerId,
        Visibility visibility,
        PublicationStatus status,
        System.Linq.Expressions.Expression<Func<ShareEntity, bool>> target,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(viewer);
        if (viewer.IsAdmin)
        {
            return AccessLevel.Admin;
        }

        if (viewer.UserId is { } uid)
        {
            if (uid == ownerId)
            {
                return AccessLevel.Owner;
            }

            var teams = viewer.TeamIds.ToList();
            var roles = await db.Shares.Where(target)
                .Where(sh => sh.UserId == uid || (sh.TeamId != null && teams.Contains(sh.TeamId.Value)))
                .Select(sh => sh.Role)
                .ToListAsync(ct);
            if (roles.Contains(ShareRole.Manager))
            {
                return AccessLevel.Manager;
            }

            if (roles.Count > 0)
            {
                return AccessLevel.Viewer;
            }
        }

        // Without ownership or a share, only approved public entries are visible.
        return visibility == Visibility.Public && status == PublicationStatus.Approved ? AccessLevel.Viewer : AccessLevel.None;
    }
}
