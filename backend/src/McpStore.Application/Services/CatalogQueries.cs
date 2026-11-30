using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Application.Services;

/// <summary>Shared loading and ownership helpers for servers and skills.</summary>
internal static class CatalogQueries
{
    public static IQueryable<ServerEntity> ServersWithDetails(this IStoreDbContext db) =>
        db.Servers.Include(s => s.Versions).Include(s => s.Owner).Include(s => s.Category);

    public static IQueryable<SkillEntity> SkillsWithDetails(this IStoreDbContext db) =>
        db.Skills.Include(s => s.Versions).ThenInclude(v => v.Files).Include(s => s.Owner).Include(s => s.Category);

    public static async Task<ServerEntity> FindServerAsync(this IStoreDbContext db, string idOrSlug, CancellationToken ct)
    {
        var query = db.ServersWithDetails();
        var server = Guid.TryParse(idOrSlug, out var id)
            ? await query.FirstOrDefaultAsync(s => s.Id == id, ct)
            : await query.FirstOrDefaultAsync(s => s.Slug == idOrSlug || s.Name == idOrSlug, ct);
        return server ?? throw new NotFoundException("Server not found");
    }

    public static async Task<SkillEntity> FindSkillAsync(this IStoreDbContext db, string idOrName, CancellationToken ct)
    {
        var query = db.SkillsWithDetails();
        var skill = Guid.TryParse(idOrName, out var id)
            ? await query.FirstOrDefaultAsync(s => s.Id == id, ct)
            : await query.FirstOrDefaultAsync(s => s.Name == idOrName, ct);
        return skill ?? throw new NotFoundException("Skill not found");
    }

    public static async Task<CategoryEntity?> CategoryBySlugAsync(this IStoreDbContext db, string? slug, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        return await db.Categories.FirstOrDefaultAsync(c => c.Slug == slug, ct)
            ?? throw new ValidationException(
                $"Unknown category '{slug}'",
                new Dictionary<string, string[]> { ["category_slug"] = [$"Unknown category '{slug}'"] });
    }

    public static bool CanManage(this ICurrentUser user, Guid ownerId) =>
        user.IsAuthenticated && (user.IsAdmin || user.UserId == ownerId);

    public static void EnsureManage(this ICurrentUser user, Guid ownerId)
    {
        if (!user.CanManage(ownerId))
        {
            throw new ForbiddenException("You do not own this publication");
        }
    }

    public static string Like(string q) => $"%{q.Trim().ToLowerInvariant().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";

    public static (int Page, int PageSize) Paging(int page, int pageSize) =>
        (Math.Max(1, page), Math.Clamp(pageSize, 1, 100));
}
