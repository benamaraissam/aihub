using McpStore.Application.Abstractions;
using McpStore.Application.Catalog;
using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Infrastructure.Persistence;

/// <summary>Adds the <see cref="DefaultCategories"/> a store does not have yet (by slug); never edits or removes rows.</summary>
public sealed class DefaultCategoriesSeeder(IStoreDbContext db, TimeProvider clock) : IDatabaseSeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var existing = await db.Categories.Select(c => c.Slug).ToListAsync(cancellationToken);
        var missing = DefaultCategories.All.Where(c => !existing.Contains(c.Slug, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        var now = clock.GetUtcNow();
        db.Categories.AddRange(missing.Select(c => new CategoryEntity
        {
            Slug = c.Slug,
            Name = c.Name,
            Description = c.Description,
            Icon = c.Icon,
            CreatedAt = now,
        }));
        await db.SaveChangesAsync(cancellationToken);
    }
}
