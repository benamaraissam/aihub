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
        server.IconId = await ReplaceAsync(server.IconId, data, cancellationToken);
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(Store.IconUrl(server.IconId.Value));
    }

    public async Task<IconDto> DeleteServerIconAsync(string idOrSlug, CancellationToken cancellationToken = default)
    {
        var server = await ManagedServerAsync(idOrSlug, cancellationToken);
        server.IconId = await ReplaceAsync(server.IconId, null, cancellationToken);
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(server.IconUrl);
    }

    public async Task<IconDto> SetSkillIconAsync(string idOrName, byte[] data, CancellationToken cancellationToken = default)
    {
        var skill = await ManagedSkillAsync(idOrName, cancellationToken);
        skill.IconId = await ReplaceAsync(skill.IconId, data, cancellationToken);
        skill.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(Store.IconUrl(skill.IconId.Value));
    }

    public async Task<IconDto> DeleteSkillIconAsync(string idOrName, CancellationToken cancellationToken = default)
    {
        var skill = await ManagedSkillAsync(idOrName, cancellationToken);
        skill.IconId = await ReplaceAsync(skill.IconId, null, cancellationToken);
        skill.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return new IconDto(null);
    }

    public async Task<CatalogIconEntity> GetAsync(Guid iconId, CancellationToken cancellationToken = default) =>
        await db.CatalogIcons.AsNoTracking().FirstOrDefaultAsync(i => i.Id == iconId, cancellationToken)
            ?? throw new NotFoundException("Icon not found");

    /// <summary>Validates the new icon (if any), stores it under a fresh random id and removes the previous one.</summary>
    private async Task<Guid?> ReplaceAsync(Guid? previous, byte[]? data, CancellationToken ct)
    {
        Guid? id = null;
        if (data is not null)
        {
            var contentType = Validate(data);
            var icon = new CatalogIconEntity { Id = Guid.NewGuid(), ContentType = contentType, Data = data, CreatedAt = clock.GetUtcNow() };
            db.CatalogIcons.Add(icon);
            id = icon.Id;
        }

        if (previous is { } old && await db.CatalogIcons.FirstOrDefaultAsync(i => i.Id == old, ct) is { } existing)
        {
            db.CatalogIcons.Remove(existing);
        }

        return id;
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
