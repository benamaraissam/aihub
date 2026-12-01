using System.Text.Json.Nodes;
using FluentValidation;
using ValidationException = McpStore.Application.Exceptions.ValidationException;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.Common;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Application.Registry;
using McpStore.Application.Validation;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Services;

/// <summary>MCP server registry: listing, publication, versions, exports, installs and reviews.</summary>
internal sealed class ServerService(
    IStoreDbContext db,
    ICurrentUser currentUser,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock,
    IValidator<ServerCreateRequest> createValidator,
    IValidator<ServerUpdateRequest> updateValidator,
    IValidator<ServerVersionRequest> versionValidator,
    IValidator<ReviewRequest> reviewValidator,
    IValidator<BundledSkillsRequest> skillsValidator,
    ISecretProtector secrets) : IServerService
{
    private StoreOptions Store => storeOptions.Value;

    public async Task<PageDto<ServerSummaryDto>> ListAsync(ServerQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (page, pageSize) = CatalogQueries.Paging(query.Page, query.PageSize);
        var auth = EnumWire.ParseOptional<AuthType>(query.Auth, "auth");
        var transport = EnumWire.ParseOptional<TransportType>(query.Transport, "transport");

        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var q = db.ServersWithDetails().VisibleTo(db, viewer);
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var like = CatalogQueries.Like(query.Q);
            q = q.Where(s => EF.Functions.Like(s.Title.ToLower(), like, "\\")
                || EF.Functions.Like(s.Summary.ToLower(), like, "\\")
                || EF.Functions.Like(s.Name.ToLower(), like, "\\")
                || EF.Functions.Like(s.TagIndex, like, "\\"));
        }

        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            q = q.Where(s => s.Category != null && s.Category.Slug == query.Category);
        }

        if (!string.IsNullOrWhiteSpace(query.Tag))
        {
            var needle = $"|{Naming.Slugify(query.Tag)}|";
            q = q.Where(s => s.TagIndex.Contains(needle));
        }

        if (auth is { } a)
        {
            q = q.Where(s => s.AuthType == a);
        }

        if (query.Gateway is { } gateway)
        {
            q = q.Where(s => s.GatewayEnabled == gateway);
        }

        if (transport is { } t)
        {
            q = q.Where(s => s.Versions.Any(v => v.IsLatest && v.Transport == t));
        }

        q = query.Sort switch
        {
            "recent" => q.OrderByDescending(s => s.UpdatedAt),
            "rating" => q.OrderByDescending(s => s.RatingAvg).ThenByDescending(s => s.RatingCount),
            "name" => q.OrderBy(s => s.Title),
            "popular" or null or "" => q.OrderByDescending(s => s.IsFeatured).ThenByDescending(s => s.InstallCount).ThenByDescending(s => s.RatingAvg),
            _ => throw new ValidationException($"Invalid sort '{query.Sort}'; expected popular, recent, rating or name"),
        };

        var total = await q.CountAsync(cancellationToken);
        var rows = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PageDto<ServerSummaryDto>(rows.Select(s => s.ToSummaryDto(Store)).ToList(), total, page, pageSize);
    }

    public async Task<IReadOnlyList<ServerSummaryDto>> FeaturedAsync(CancellationToken cancellationToken = default)
    {
        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var rows = await db.ServersWithDetails()
            .VisibleTo(db, viewer)
            .Where(s => s.IsFeatured)
            .OrderByDescending(s => s.InstallCount)
            .Take(8)
            .ToListAsync(cancellationToken);
        return rows.Select(s => s.ToSummaryDto(Store)).ToList();
    }

    public async Task<ServerDetailDto> GetAsync(string idOrSlug, CancellationToken cancellationToken = default)
    {
        var (server, access) = await FindAsync(idOrSlug, AccessLevel.Viewer, cancellationToken);
        return await DetailAsync(server, access, cancellationToken);
    }

    public async Task<ServerDetailDto> CreateAsync(ServerCreateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        await createValidator.EnsureValidAsync(request, cancellationToken);
        if (await db.Servers.AnyAsync(s => s.Name == request.Name, cancellationToken))
        {
            throw new ConflictException("A server with this name already exists");
        }

        var slug = Naming.ServerSlug(request.Name);
        if (await db.Servers.AnyAsync(s => s.Slug == slug, cancellationToken))
        {
            slug = $"{slug}-{userId.ToString("N")[..6]}";
        }

        var now = clock.GetUtcNow();
        var server = new ServerEntity
        {
            Name = request.Name,
            Slug = slug,
            Title = request.Title.Trim(),
            Summary = request.Summary.Trim(),
            Readme = request.Readme,
            IconUrl = request.IconUrl,
            Homepage = request.Homepage,
            RepositoryUrl = request.RepositoryUrl,
            License = request.License,
            Category = await db.CategoryBySlugAsync(request.CategorySlug, cancellationToken),
            OwnerId = userId,
            AuthType = request.AuthType ?? DerivedAuthType(request.InitialVersion),
            OAuthMetadata = request.OauthMetadata,
            Visibility = request.Visibility,
            Status = Publication.InitialStatus(request.Visibility, currentUser.IsAdmin, Store.RequireModeration),
            CreatedAt = now,
            UpdatedAt = now,
        };
        server.SetTags(request.Tags);
        server.AddVersion(ToEntity(request.InitialVersion!, now));
        db.Servers.Add(server);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(server.Slug, cancellationToken);
    }

    public async Task<ServerDetailDto> UpdateAsync(string idOrSlug, ServerUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        currentUser.RequireUserId();
        var (server, access) = await FindAsync(idOrSlug, AccessLevel.Manager, cancellationToken);
        await updateValidator.EnsureValidAsync(request, cancellationToken);

        if (request.Title is not null)
        {
            server.Title = request.Title.Trim();
        }

        if (request.Summary is not null)
        {
            server.Summary = request.Summary.Trim();
        }

        if (request.Readme is not null)
        {
            server.Readme = request.Readme;
        }

        if (request.IconUrl is not null)
        {
            server.IconUrl = NullIfEmpty(request.IconUrl);
        }

        if (request.Homepage is not null)
        {
            server.Homepage = NullIfEmpty(request.Homepage);
        }

        if (request.RepositoryUrl is not null)
        {
            server.RepositoryUrl = NullIfEmpty(request.RepositoryUrl);
        }

        if (request.License is not null)
        {
            server.License = NullIfEmpty(request.License);
        }

        if (request.Tags is not null)
        {
            server.SetTags(request.Tags);
        }

        if (request.AuthType is { } authType)
        {
            server.AuthType = authType;
        }

        if (request.OauthMetadata is not null)
        {
            server.OAuthMetadata = request.OauthMetadata;
        }

        if (request.CategorySlug is not null)
        {
            server.Category = await db.CategoryBySlugAsync(request.CategorySlug, cancellationToken);
            server.CategoryId = server.Category?.Id;
        }

        if (server.Status == PublicationStatus.Rejected)
        {
            server.Status = PublicationStatus.Pending;
        }

        if (request.Visibility is { } visibility && visibility != server.Visibility)
        {
            server.Visibility = visibility;
            server.Status = Publication.StatusAfterVisibilityChange(server.Status, visibility, currentUser.IsAdmin, Store.RequireModeration);
        }

        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return await DetailAsync(server, access, cancellationToken);
    }

    public async Task DeleteAsync(string idOrSlug, CancellationToken cancellationToken = default)
    {
        currentUser.RequireUserId();
        var (server, _) = await FindAsync(idOrSlug, AccessLevel.Owner, cancellationToken);
        var installs = await db.Installs.Where(i => i.TargetType == InstallTarget.Server && i.TargetId == server.Id).ToListAsync(cancellationToken);
        db.Installs.RemoveRange(installs);
        db.CatalogIcons.RemoveRange(await db.CatalogIcons.Where(i => i.Id == server.IconId).ToListAsync(cancellationToken));
        db.Servers.Remove(server);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<ServerVersionDto> AddVersionAsync(string idOrSlug, ServerVersionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        currentUser.RequireUserId();
        var (server, _) = await FindAsync(idOrSlug, AccessLevel.Manager, cancellationToken);
        await versionValidator.EnsureValidAsync(request, cancellationToken);
        if (server.Versions.Any(v => v.Version == request.Version))
        {
            throw new ConflictException("This version already exists");
        }

        var version = ToEntity(request, clock.GetUtcNow());
        server.AddVersion(version);
        server.UpdatedAt = version.CreatedAt;
        db.ServerVersions.Add(version);
        await db.SaveChangesAsync(cancellationToken);
        return version.ToDto();
    }

    public async Task<JsonObject> ServerJsonAsync(string idOrSlug, string? version, CancellationToken cancellationToken = default)
    {
        var server = await FindVisibleAsync(idOrSlug, cancellationToken);
        return RegistryExport.ServerJson(server, PickVersion(server, version), Store);
    }

    public async Task<JsonObject> ConfigsAsync(string idOrSlug, string? version, CancellationToken cancellationToken = default)
    {
        var server = await FindVisibleAsync(idOrSlug, cancellationToken);
        var picked = PickVersion(server, version);
        return RegistryExport.ClientConfigs(server, picked, Store, ClientHeadersOf(server, picked));
    }

    public async Task<IReadOnlyList<SkillSummaryDto>> SetBundledSkillsAsync(string idOrSlug, BundledSkillsRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        currentUser.RequireUserId();
        var (server, _) = await FindAsync(idOrSlug, AccessLevel.Manager, cancellationToken);
        await skillsValidator.EnsureValidAsync(request, cancellationToken);
        var version = server.LatestVersion ?? throw new ConflictException("This server has no version yet");
        version.BundledSkills = [.. request.BundledSkills.Select(n => n.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal)];
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return await BundledSkillsAsync(server.Slug, cancellationToken);
    }

    public async Task<IReadOnlyList<SkillSummaryDto>> BundledSkillsAsync(string idOrSlug, CancellationToken cancellationToken = default)
    {
        var server = await FindVisibleAsync(idOrSlug, cancellationToken);
        var names = server.LatestVersion?.BundledSkills ?? [];
        if (names.Count == 0)
        {
            return [];
        }

        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var skills = await db.SkillsWithDetails()
            .VisibleTo(db, viewer)
            .Where(s => names.Contains(s.Name))
            .ToListAsync(cancellationToken);
        return skills.OrderBy(s => names.IndexOf(s.Name)).Select(s => s.ToSummaryDto(Store)).ToList();
    }

    public async Task<InstallResultDto> InstallAsync(string idOrSlug, bool install, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var server = await FindVisibleAsync(idOrSlug, cancellationToken);
        var existing = await db.Installs.FirstOrDefaultAsync(
            i => i.UserId == userId && i.TargetType == InstallTarget.Server && i.TargetId == server.Id, cancellationToken);
        if (install && existing is null)
        {
            db.Installs.Add(new InstallEntity { UserId = userId, TargetType = InstallTarget.Server, TargetId = server.Id, CreatedAt = clock.GetUtcNow() });
            server.InstallCount++;
            await db.SaveChangesAsync(cancellationToken);
        }
        else if (!install && existing is not null)
        {
            db.Installs.Remove(existing);
            server.InstallCount = Math.Max(0, server.InstallCount - 1);
            await db.SaveChangesAsync(cancellationToken);
        }

        return new InstallResultDto(install, server.InstallCount);
    }

    public async Task<IReadOnlyList<ReviewDto>> ReviewsAsync(string idOrSlug, CancellationToken cancellationToken = default)
    {
        var server = await FindVisibleAsync(idOrSlug, cancellationToken);
        var reviews = await db.Reviews.Include(r => r.User)
            .Where(r => r.ServerId == server.Id)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);
        return reviews.Select(r => r.ToDto()).ToList();
    }

    public async Task<ReviewDto> UpsertReviewAsync(string idOrSlug, ReviewRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var userId = currentUser.RequireUserId();
        await reviewValidator.EnsureValidAsync(request, cancellationToken);
        var server = await FindVisibleAsync(idOrSlug, cancellationToken);
        var review = await db.Reviews.Include(r => r.User).FirstOrDefaultAsync(r => r.ServerId == server.Id && r.UserId == userId, cancellationToken);
        if (review is null)
        {
            review = new ReviewEntity { ServerId = server.Id, UserId = userId, CreatedAt = clock.GetUtcNow() };
            db.Reviews.Add(review);
        }

        review.Rating = request.Rating;
        review.Title = request.Title;
        review.Body = request.Body;
        await db.SaveChangesAsync(cancellationToken);

        var ratings = await db.Reviews.Where(r => r.ServerId == server.Id).Select(r => r.Rating).ToListAsync(cancellationToken);
        server.ApplyRatings(ratings);
        await db.SaveChangesAsync(cancellationToken);
        review.User ??= await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        return review.ToDto();
    }

    public async Task<IReadOnlyList<ServerSummaryDto>> MineAsync(CancellationToken cancellationToken = default)
    {
        currentUser.RequireUserId();
        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var rows = await db.ServersWithDetails().ManagedBy(db, viewer).OrderByDescending(s => s.UpdatedAt).ToListAsync(cancellationToken);
        return rows.Select(s => s.ToSummaryDto(Store)).ToList();
    }

    private async Task<ServerEntity> FindVisibleAsync(string idOrSlug, CancellationToken ct) =>
        (await FindAsync(idOrSlug, AccessLevel.Viewer, ct)).Server;

    private async Task<(ServerEntity Server, AccessLevel Access)> FindAsync(string idOrSlug, AccessLevel required, CancellationToken ct)
    {
        var server = await db.FindServerAsync(idOrSlug, ct);
        var access = await db.AccessAsync(await db.ViewerAsync(currentUser, ct), server, ct);
        access.Ensure(required, "Server not found");
        return (server, access);
    }

    private async Task<ServerDetailDto> DetailAsync(ServerEntity server, AccessLevel access, CancellationToken ct)
    {
        var installed = currentUser.UserId is { } uid && await db.Installs.AnyAsync(
            i => i.UserId == uid && i.TargetType == InstallTarget.Server && i.TargetId == server.Id, ct);
        return server.ToDetailDto(Store, installed, access) with { ClientHeaders = ClientHeadersOf(server, server.LatestVersion) };
    }

    private IReadOnlyList<string> ClientHeadersOf(ServerEntity server, ServerVersionEntity? version) =>
        ClientHeaders.For(server, version, secrets.Unprotect(server.GatewaySecretsProtected).Keys);

    private static ServerVersionEntity PickVersion(ServerEntity server, string? version) =>
        (string.IsNullOrEmpty(version) ? server.LatestVersion : server.Versions.FirstOrDefault(v => v.Version == version))
        ?? throw new NotFoundException("Version not found");

    /// <summary>A package that needs a secret variable is an API key server; remote servers declare theirs through the Connection settings.</summary>
    private static AuthType DerivedAuthType(ServerVersionRequest? version) =>
        version is { RegistryType: not PackageRegistry.Remote } && version.EnvVars.Any(e => e.Secret) ? AuthType.ApiKey : AuthType.None;

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static ServerVersionEntity ToEntity(ServerVersionRequest r, DateTimeOffset now) => new()
    {
        Version = r.Version,
        Changelog = r.Changelog,
        Transport = r.Transport,
        RegistryType = r.RegistryType,
        PackageIdentifier = NullIfEmptyStatic(r.PackageIdentifier),
        RemoteUrl = NullIfEmptyStatic(r.RemoteUrl),
        RuntimeHint = NullIfEmptyStatic(r.RuntimeHint),
        RunArgs = [.. r.RunArgs],
        EnvVars = [.. r.EnvVars],
        Headers = [.. r.Headers],
        Tools = [.. r.Tools],
        Resources = [.. r.Resources],
        Prompts = [.. r.Prompts],
        BundledSkills = [.. r.BundledSkills],
        CreatedAt = now,
    };

    private static string? NullIfEmptyStatic(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
