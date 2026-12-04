using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Application.Registry;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Marketplace;

/// <summary>How to add the store as a plugin marketplace.</summary>
public sealed record MarketplaceInfoDto(string Name, string GitHttpUrl, string GitFileUri, string JsonUrl, IReadOnlyList<string> Plugins, MarketplaceVsCodeDto Vscode);

/// <summary>VS Code hints.</summary>
public sealed record MarketplaceVsCodeDto(string Setting, string Note);

public interface IMarketplaceService
{
    Task<JsonObject> DocumentAsync(CancellationToken cancellationToken = default);

    Task<FileDownload> ServerArchiveAsync(string slug, CancellationToken cancellationToken = default);

    Task<FileDownload> SkillArchiveAsync(string name, CancellationToken cancellationToken = default);

    Task<MarketplaceInfoDto> InfoAsync(CancellationToken cancellationToken = default);

    /// <summary>Synchronises the git repository with the catalogue, then serves the smart HTTP request.</summary>
    Task<GitHttpResponse> GitAsync(GitHttpRequest request, CancellationToken cancellationToken = default);
}

internal sealed class MarketplaceService(IStoreDbContext db, IGitMarketplace git, ISecretProtector secrets, IOptions<StoreOptions> storeOptions) : IMarketplaceService
{
    private StoreOptions Store => storeOptions.Value;

    /// <summary>Headers each user sends to a server behind the gateway (the store's own gateway values excluded).</summary>
    private IReadOnlyList<string> ClientHeadersOf(ServerEntity server, ServerVersionEntity version) =>
        ClientHeaders.For(server, version, secrets.Unprotect(server.GatewaySecretsProtected).Keys);

    public async Task<JsonObject> DocumentAsync(CancellationToken cancellationToken = default)
    {
        var (servers, skills) = await CatalogueAsync(cancellationToken);
        return MarketplaceBuilder.Document(servers, skills, Store, relativeSources: false, ClientHeadersOf);
    }

    public async Task<FileDownload> ServerArchiveAsync(string slug, CancellationToken cancellationToken = default)
    {
        var server = await db.Servers.AsNoTracking().Include(s => s.Versions).Include(s => s.Owner)
            .FirstOrDefaultAsync(s => s.Slug == slug && s.Status == PublicationStatus.Approved && s.Visibility == Visibility.Public, cancellationToken);
        if (server?.LatestVersion is not { } version)
        {
            throw new NotFoundException("Server not found");
        }

        return new FileDownload(MarketplaceBuilder.ServerPluginArchive(server, version, Store, ClientHeadersOf(server, version)), "application/zip", $"{slug}.zip");
    }

    public async Task<FileDownload> SkillArchiveAsync(string name, CancellationToken cancellationToken = default)
    {
        var skill = await db.Skills.AsNoTracking().Include(s => s.Versions).ThenInclude(v => v.Files).Include(s => s.Owner)
            .FirstOrDefaultAsync(s => s.Name == name && s.Status == PublicationStatus.Approved && s.Visibility == Visibility.Public, cancellationToken);
        if (skill?.LatestVersion is not { } version)
        {
            throw new NotFoundException("Skill not found");
        }

        return new FileDownload(MarketplaceBuilder.SkillPluginArchive(skill, version), "application/zip", $"{name}.zip");
    }

    public async Task<MarketplaceInfoDto> InfoAsync(CancellationToken cancellationToken = default)
    {
        var (servers, skills) = await CatalogueAsync(cancellationToken);
        await SyncAsync(servers, skills, cancellationToken);
        var doc = MarketplaceBuilder.Document(servers, skills, Store, relativeSources: true, ClientHeadersOf);
        return new MarketplaceInfoDto(
            Store.MarketplaceName,
            $"{Store.PublicBase}/{MarketplaceBuilder.RepositoryName}",
            new Uri(git.RepositoryPath).AbsoluteUri,
            $"{Store.PublicBase}/marketplace.json",
            doc["plugins"]!.AsArray().Select(p => p!["name"]!.GetValue<string>()).ToList(),
            new MarketplaceVsCodeDto(
                "chat.plugins.marketplaces",
                "Add this Git URL as a marketplace source; it needs no local file."));
    }

    public async Task<GitHttpResponse> GitAsync(GitHttpRequest request, CancellationToken cancellationToken = default)
    {
        var (servers, skills) = await CatalogueAsync(cancellationToken);
        await SyncAsync(servers, skills, cancellationToken);
        return await git.HandleAsync(request, cancellationToken);
    }

    private async Task SyncAsync(
        IReadOnlyList<(ServerEntity, ServerVersionEntity)> servers,
        IReadOnlyList<(SkillEntity, SkillVersionEntity)> skills,
        CancellationToken ct)
    {
        var tree = MarketplaceBuilder.RepositoryTree(servers, skills, Store, ClientHeadersOf);
        await git.EnsureSyncedAsync(tree, MarketplaceBuilder.Fingerprint(tree), ct);
    }

    private async Task<(List<(ServerEntity, ServerVersionEntity)> Servers, List<(SkillEntity, SkillVersionEntity)> Skills)> CatalogueAsync(CancellationToken ct)
    {
        var servers = await db.Servers.AsNoTracking().Include(s => s.Versions).Include(s => s.Owner).Include(s => s.Category)
            .Where(s => s.Status == PublicationStatus.Approved && s.Visibility == Visibility.Public).OrderBy(s => s.Name).ToListAsync(ct);
        var skills = await db.Skills.AsNoTracking().Include(s => s.Versions).ThenInclude(v => v.Files).Include(s => s.Owner)
            .Where(s => s.Status == PublicationStatus.Approved && s.Visibility == Visibility.Public).OrderBy(s => s.Name).ToListAsync(ct);
        return (
            servers.Where(s => s.LatestVersion is not null).Select(s => (s, s.LatestVersion!)).ToList(),
            skills.Where(s => s.LatestVersion is not null).Select(s => (s, s.LatestVersion!)).ToList());
    }
}
