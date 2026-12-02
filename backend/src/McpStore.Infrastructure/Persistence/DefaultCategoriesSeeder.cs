using McpStore.Application.Abstractions;
using McpStore.Application.Catalog;
using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Infrastructure.Persistence;

/// <summary>
/// Adds the <see cref="DefaultCategories"/> to a store that has no categories yet (its first start). Once a store has
/// categories they belong to it: a removed or renamed default is never put back.
/// </summary>
public sealed class DefaultCategoriesSeeder(IStoreDbContext db, TimeProvider clock) : IDatabaseSeeder
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (await db.Categories.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        db.Categories.AddRange(DefaultCategories.All.Select(c => new CategoryEntity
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
