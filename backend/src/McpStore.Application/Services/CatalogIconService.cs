using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Services;

internal sealed class CatalogIconService(IStoreDbContext db, ICurrentUser currentUser, IOptions<StoreOptions> storeOptions, TimeProvider clock) : ICatalogIconService
{
    private StoreOptions Store => storeOptions.Value;

    public async Task<IconDto> SetServerIconAsync(string idOrSlug, byte[] data, CancellationToken cancellationToken = default)
    {
        var server = await ManagedServerAsync(idOrSlug, cancellationToken);
        var iconId = Add(data);
        await RemoveAsync(server.IconId, cancellationToken);
        server.IconId = iconId;
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(Store.IconUrl(iconId));
    }

    public async Task<IconDto> DeleteServerIconAsync(string idOrSlug, CancellationToken cancellationToken = default)
    {
        var server = await ManagedServerAsync(idOrSlug, cancellationToken);
        await RemoveAsync(server.IconId, cancellationToken);
        server.IconId = null;
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(server.IconUrl);
    }

    public async Task<IconDto> SetSkillIconAsync(string idOrName, byte[] data, CancellationToken cancellationToken = default)
    {
        var skill = await ManagedSkillAsync(idOrName, cancellationToken);
        var iconId = Add(data);
        await RemoveAsync(skill.IconId, cancellationToken);
        skill.IconId = iconId;
        skill.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(Store.IconUrl(iconId));
    }

    public async Task<IconDto> DeleteSkillIconAsync(string idOrName, CancellationToken cancellationToken = default)
    {
        var skill = await ManagedSkillAsync(idOrName, cancellationToken);
        await RemoveAsync(skill.IconId, cancellationToken);
        skill.IconId = null;
        skill.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(null);
    }

    public async Task<CatalogIconEntity> GetAsync(Guid iconId, CancellationToken cancellationToken = default) =>
        await db.CatalogIcons.AsNoTracking().FirstOrDefaultAsync(i => i.Id == iconId, cancellationToken)
            ?? throw new NotFoundException("Icon not found");

    /// <summary>Validates a new icon and stores it under a fresh random id (saved with the caller's changes).</summary>
    private Guid Add(byte[] data)
    {
        var icon = new CatalogIconEntity { Id = Guid.NewGuid(), ContentType = Validate(data), Data = data, CreatedAt = clock.GetUtcNow() };
        db.CatalogIcons.Add(icon);
        return icon.Id;
    }

    /// <summary>Removes the previous icon, if any (saved with the caller's changes).</summary>
    private async Task RemoveAsync(Guid? previous, CancellationToken ct)
    {
        if (previous is { } old && await db.CatalogIcons.FirstOrDefaultAsync(i => i.Id == old, ct) is { } existing)
        {
            db.CatalogIcons.Remove(existing);
        }
    }

    private static string Validate(byte[] data)
    {
        if (data.Length == 0)
        {
            throw Invalid("The icon file is empty");
        }

        if (data.Length > IconRules.MaxBytes)
        {
            throw Invalid($"The icon must be {IconRules.MaxBytes / 1024} KB or smaller");
        }

        var contentType = IconRules.DetectContentType(data) ?? throw Invalid("Use a PNG, JPEG, WebP or SVG image");
        if (contentType == IconRules.Svg && !IconRules.IsSafeSvg(data))
        {
            throw Invalid("SVG icons cannot contain scripts, event handlers or embedded content");
        }

        return contentType;
    }

    private static ValidationException Invalid(string message) =>
        new(message, new Dictionary<string, string[]> { ["file"] = [message] });

    private async Task<ServerEntity> ManagedServerAsync(string idOrSlug, CancellationToken ct)
    {
        currentUser.RequireUserId();
        var server = await db.FindServerAsync(idOrSlug, ct);
        (await db.AccessAsync(await db.ViewerAsync(currentUser, ct), server, ct)).Ensure(AccessLevel.Manager, "Server not found");
        return server;
    }

    private async Task<SkillEntity> ManagedSkillAsync(string idOrName, CancellationToken ct)
    {
        currentUser.RequireUserId();
        var skill = await db.FindSkillAsync(idOrName, ct);
        (await db.AccessAsync(await db.ViewerAsync(currentUser, ct), skill, ct)).Ensure(AccessLevel.Manager, "Skill not found");
        return skill;
    }
}
