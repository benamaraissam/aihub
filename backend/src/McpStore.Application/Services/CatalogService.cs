using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Application.Services;

/// <summary>Categories and tag cloud (approved publications only).</summary>
internal sealed class CatalogService(IStoreDbContext db) : ICatalogService
{
    public async Task<IReadOnlyList<CategoryDto>> CategoriesAsync(CancellationToken cancellationToken = default)
    {
        var categories = await db.Categories.OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var serverCounts = await db.Servers.Where(s => s.Status == PublicationStatus.Approved && s.CategoryId != null)
            .GroupBy(s => s.CategoryId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key!.Value, g => g.Count, cancellationToken);
        var skillCounts = await db.Skills.Where(s => s.Status == PublicationStatus.Approved && s.CategoryId != null)
            .GroupBy(s => s.CategoryId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key!.Value, g => g.Count, cancellationToken);
        return categories.Select(c => c.ToDto(serverCounts.GetValueOrDefault(c.Id), skillCounts.GetValueOrDefault(c.Id))).ToList();
    }

    public async Task<IReadOnlyList<TagCountDto>> TagsAsync(CancellationToken cancellationToken = default)
    {
        var serverTags = await db.Servers.Where(s => s.Status == PublicationStatus.Approved).Select(s => s.TagIndex).ToListAsync(cancellationToken);
        var skillTags = await db.Skills.Where(s => s.Status == PublicationStatus.Approved).Select(s => s.TagIndex).ToListAsync(cancellationToken);
        return serverTags.Concat(skillTags)
            .SelectMany(index => index.Split('|', StringSplitOptions.RemoveEmptyEntries))
            .GroupBy(t => t, StringComparer.Ordinal)
            .Select(g => new TagCountDto(g.Key, g.Count()))
            .OrderByDescending(t => t.Count).ThenBy(t => t.Tag, StringComparer.Ordinal)
            .Take(50)
            .ToList();
    }
}
