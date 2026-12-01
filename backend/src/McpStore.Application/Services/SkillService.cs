using System.Text;
using FluentValidation;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Application.Skills;
using McpStore.Application.Validation;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ValidationException = McpStore.Application.Exceptions.ValidationException;

namespace McpStore.Application.Services;

/// <summary>Agent Skills registry: validation, publication (JSON or zip), versions, files and downloads.</summary>
internal sealed class SkillService(
    IStoreDbContext db,
    ICurrentUser currentUser,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock,
    IValidator<SkillPublishRequest> publishValidator) : ISkillService
{
    private StoreOptions Store => storeOptions.Value;

    public async Task<PageDto<SkillSummaryDto>> ListAsync(SkillQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (page, pageSize) = CatalogQueries.Paging(query.Page, query.PageSize);
        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var q = db.SkillsWithDetails().VisibleTo(db, viewer);
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var like = CatalogQueries.Like(query.Q);
            q = q.Where(s => EF.Functions.Like(s.Name.ToLower(), like, "\\")
                || EF.Functions.Like(s.Description.ToLower(), like, "\\")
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

        q = query.Sort switch
        {
            "recent" => q.OrderByDescending(s => s.UpdatedAt),
            "name" => q.OrderBy(s => s.Name),
            "popular" or null or "" => q.OrderByDescending(s => s.IsFeatured).ThenByDescending(s => s.InstallCount),
            _ => throw new ValidationException($"Invalid sort '{query.Sort}'; expected popular, recent or name"),
        };

        var total = await q.CountAsync(cancellationToken);
        var rows = await q.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PageDto<SkillSummaryDto>(rows.Select(s => s.ToSummaryDto(Store)).ToList(), total, page, pageSize);
    }

    public async Task<IReadOnlyList<SkillSummaryDto>> FeaturedAsync(CancellationToken cancellationToken = default)
    {
        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var rows = await db.SkillsWithDetails()
            .VisibleTo(db, viewer)
            .Where(s => s.IsFeatured)
            .OrderByDescending(s => s.InstallCount)
            .Take(8)
            .ToListAsync(cancellationToken);
        return rows.Select(s => s.ToSummaryDto(Store)).ToList();
    }

    public SkillValidationResultDto Validate(SkillPublishRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var parsed = Parse(RawFiles(request.Files));
        return new SkillValidationResultDto
        {
            Name = parsed.Name,
            Description = parsed.Description,
            License = parsed.License,
            AllowedTools = parsed.AllowedTools,
            Compatibility = parsed.Compatibility,
            Frontmatter = parsed.Frontmatter,
            Files = parsed.Files.Select(f => new SkillValidationFileDto(f.Path, f.Size)).ToList(),
            TotalBytes = parsed.TotalBytes,
        };
    }

    public async Task<SkillDetailDto> PublishAsync(SkillPublishRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        currentUser.RequireUserId();
        await publishValidator.EnsureValidAsync(request, cancellationToken);
        var parsed = Parse(RawFiles(request.Files));
        return await SaveAsync(parsed, request, cancellationToken);
    }

    public async Task<SkillDetailDto> PublishZipAsync(Stream archive, SkillPublishRequest metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(metadata);
        currentUser.RequireUserId();
        await publishValidator.EnsureValidAsync(metadata, cancellationToken);
        Dictionary<string, byte[]> raw;
        try
        {
            raw = SkillPackageParser.FilesFromZip(archive, Store.MaxSkillTotalBytes);
        }
        catch (SkillValidationException ex)
        {
            throw Invalid(ex.Message);
        }

        return await SaveAsync(Parse(raw), metadata, cancellationToken);
    }

    public async Task<SkillDetailDto> GetAsync(string idOrName, CancellationToken cancellationToken = default)
    {
        var (skill, access) = await FindAsync(idOrName, AccessLevel.Viewer, cancellationToken);
        return await DetailAsync(skill, access, cancellationToken);
    }

    public async Task<SkillDetailDto> UpdateAsync(string idOrName, SkillUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        currentUser.RequireUserId();
        var (skill, access) = await FindAsync(idOrName, AccessLevel.Manager, cancellationToken);
        if (request.Tags is not null)
        {
            skill.SetTags(request.Tags);
        }

        if (request.RepositoryUrl is not null)
        {
            skill.RepositoryUrl = string.IsNullOrWhiteSpace(request.RepositoryUrl) ? null : request.RepositoryUrl.Trim();
        }

        if (request.CategorySlug is not null)
        {
            skill.Category = await db.CategoryBySlugAsync(request.CategorySlug, cancellationToken);
            skill.CategoryId = skill.Category?.Id;
        }

        if (request.Visibility is { } visibility && visibility != skill.Visibility)
        {
            skill.Visibility = visibility;
            skill.Status = Publication.StatusAfterVisibilityChange(skill.Status, visibility, currentUser.IsAdmin, Store.RequireModeration);
        }

        skill.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return await DetailAsync(skill, access, cancellationToken);
    }

    public async Task DeleteAsync(string idOrName, CancellationToken cancellationToken = default)
    {
        currentUser.RequireUserId();
        var (skill, _) = await FindAsync(idOrName, AccessLevel.Owner, cancellationToken);
        var installs = await db.Installs.Where(i => i.TargetType == InstallTarget.Skill && i.TargetId == skill.Id).ToListAsync(cancellationToken);
        db.Installs.RemoveRange(installs);
        db.CatalogIcons.RemoveRange(await db.CatalogIcons.Where(i => i.Id == skill.IconId).ToListAsync(cancellationToken));
        db.Skills.Remove(skill);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SkillVersionDto>> VersionsAsync(string idOrName, CancellationToken cancellationToken = default)
    {
        var skill = await FindVisibleAsync(idOrName, cancellationToken);
        return skill.Versions.OrderByDescending(v => v.CreatedAt).Select(v => v.ToDto()).ToList();
    }

    public async Task<string> SkillMarkdownAsync(string idOrName, string? version, CancellationToken cancellationToken = default)
    {
        var skill = await FindVisibleAsync(idOrName, cancellationToken);
        var file = PickVersion(skill, version).Files.FirstOrDefault(f => f.Path == SkillPackageParser.SkillFile);
        return file?.Content ?? string.Empty;
    }

    public async Task<SkillFileContentDto> FileAsync(string idOrName, string path, string? version, CancellationToken cancellationToken = default)
    {
        var skill = await FindVisibleAsync(idOrName, cancellationToken);
        var file = PickVersion(skill, version).Files.FirstOrDefault(f => f.Path == path)
            ?? throw new NotFoundException("File not found");
        return new SkillFileContentDto
        {
            Id = file.Id,
            Path = file.Path,
            Size = file.Size,
            IsBinary = file.IsBinary,
            Executable = file.Executable,
            Content = file.Content,
        };
    }

    public async Task<FileDownload> DownloadAsync(string idOrName, string? version, CancellationToken cancellationToken = default)
    {
        var skill = await FindVisibleAsync(idOrName, cancellationToken);
        var v = PickVersion(skill, version);
        var zip = SkillPackageParser.BuildZip(skill.Name, v.Files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => (f.Path, f.GetBytes(), f.Executable)));
        return new FileDownload(zip, "application/zip", $"{skill.Name}-{v.Version}.zip");
    }

    public async Task<InstallResultDto> InstallAsync(string idOrName, bool install, CancellationToken cancellationToken = default)
    {
        var userId = currentUser.RequireUserId();
        var skill = await FindVisibleAsync(idOrName, cancellationToken);
        var existing = await db.Installs.FirstOrDefaultAsync(
            i => i.UserId == userId && i.TargetType == InstallTarget.Skill && i.TargetId == skill.Id, cancellationToken);
        if (install && existing is null)
        {
            db.Installs.Add(new InstallEntity { UserId = userId, TargetType = InstallTarget.Skill, TargetId = skill.Id, CreatedAt = clock.GetUtcNow() });
            skill.InstallCount++;
            await db.SaveChangesAsync(cancellationToken);
        }
        else if (!install && existing is not null)
        {
            db.Installs.Remove(existing);
            skill.InstallCount = Math.Max(0, skill.InstallCount - 1);
            await db.SaveChangesAsync(cancellationToken);
        }

        return new InstallResultDto(install, skill.InstallCount);
    }

    public async Task<IReadOnlyList<SkillSummaryDto>> MineAsync(CancellationToken cancellationToken = default)
    {
        currentUser.RequireUserId();
        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var rows = await db.SkillsWithDetails().ManagedBy(db, viewer).OrderByDescending(s => s.UpdatedAt).ToListAsync(cancellationToken);
        return rows.Select(s => s.ToSummaryDto(Store)).ToList();
    }

    private async Task<SkillDetailDto> SaveAsync(ParsedSkill parsed, SkillPublishRequest request, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var now = clock.GetUtcNow();
        var skill = await db.SkillsWithDetails().FirstOrDefaultAsync(s => s.Name == parsed.Name, ct);
        var access = AccessLevel.Owner;
        if (skill is null)
        {
            var visibility = request.Visibility ?? Visibility.Public;
            skill = new SkillEntity
            {
                Name = parsed.Name,
                Description = parsed.Description,
                License = parsed.License,
                Category = await db.CategoryBySlugAsync(request.CategorySlug, ct),
                OwnerId = userId,
                RepositoryUrl = string.IsNullOrWhiteSpace(request.RepositoryUrl) ? null : request.RepositoryUrl.Trim(),
                Visibility = visibility,
                Status = Publication.InitialStatus(visibility, currentUser.IsAdmin, Store.RequireModeration),
                CreatedAt = now,
            };
            skill.SetTags(request.Tags);
            db.Skills.Add(skill);
        }
        else
        {
            access = await db.AccessAsync(await db.ViewerAsync(currentUser, ct), skill, ct);
            if (access == AccessLevel.None)
            {
                // The name is taken by a skill the caller cannot see (private or pending): do not reveal it.
                throw new ConflictException($"The skill name '{skill.Name}' is already used");
            }

            access.Ensure(AccessLevel.Manager, "Skill not found");

            if (skill.Versions.Any(v => v.Version == request.Version))
            {
                throw new ConflictException($"Version {request.Version} already exists for {skill.Name}");
            }

            skill.Description = parsed.Description;
            skill.License = parsed.License;
            if (request.Tags.Count > 0)
            {
                skill.SetTags(request.Tags);
            }

            if (!string.IsNullOrWhiteSpace(request.CategorySlug))
            {
                skill.Category = await db.CategoryBySlugAsync(request.CategorySlug, ct);
            }

            if (!string.IsNullOrWhiteSpace(request.RepositoryUrl))
            {
                skill.RepositoryUrl = request.RepositoryUrl.Trim();
            }
        }

        var version = BuildVersion(parsed, request.Version, request.Changelog, now);
        skill.AddVersion(version);
        if (db.Skills.Entry(skill).State != EntityState.Added)
        {
            db.SkillVersions.Add(version);
        }

        skill.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return await DetailAsync(skill, access, ct);
    }

    internal static SkillVersionEntity BuildVersion(ParsedSkill parsed, string version, string? changelog, DateTimeOffset now)
    {
        var entity = new SkillVersionEntity
        {
            Version = version,
            Changelog = changelog,
            Frontmatter = parsed.Frontmatter,
            AllowedTools = [.. parsed.AllowedTools],
            Compatibility = parsed.Compatibility,
            BodyMarkdown = parsed.BodyMarkdown,
            TotalBytes = parsed.TotalBytes,
            CreatedAt = now,
        };
        foreach (var f in parsed.Files)
        {
            entity.Files.Add(new SkillFileEntity
            {
                Path = f.Path,
                Content = f.Content,
                Size = f.Size,
                IsBinary = f.IsBinary,
                Executable = f.Executable,
                CreatedAt = now,
            });
        }

        return entity;
    }

    private ParsedSkill Parse(IReadOnlyDictionary<string, byte[]> raw)
    {
        try
        {
            return SkillPackageParser.Parse(raw, Store.MaxSkillFileBytes, Store.MaxSkillTotalBytes);
        }
        catch (SkillValidationException ex)
        {
            throw Invalid(ex.Message);
        }
    }

    private static Dictionary<string, byte[]> RawFiles(IEnumerable<SkillFileRequest> files)
    {
        var raw = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            try
            {
                raw[f.Path] = f.IsBinary ? Convert.FromBase64String(f.Content) : Encoding.UTF8.GetBytes(f.Content);
            }
            catch (FormatException)
            {
                throw Invalid($"File '{f.Path}' is marked binary but its content is not valid base64");
            }
        }

        return raw;
    }

    private static ValidationException Invalid(string message) =>
        new(message, new Dictionary<string, string[]> { ["files"] = [message] });

    private async Task<SkillEntity> FindVisibleAsync(string idOrName, CancellationToken ct) =>
        (await FindAsync(idOrName, AccessLevel.Viewer, ct)).Skill;

    private async Task<(SkillEntity Skill, AccessLevel Access)> FindAsync(string idOrName, AccessLevel required, CancellationToken ct)
    {
        var skill = await db.FindSkillAsync(idOrName, ct);
        var access = await db.AccessAsync(await db.ViewerAsync(currentUser, ct), skill, ct);
        access.Ensure(required, "Skill not found");
        return (skill, access);
    }

    private async Task<SkillDetailDto> DetailAsync(SkillEntity skill, AccessLevel access, CancellationToken ct)
    {
        var installed = currentUser.UserId is { } uid && await db.Installs.AnyAsync(
            i => i.UserId == uid && i.TargetType == InstallTarget.Skill && i.TargetId == skill.Id, ct);
        if (skill.Owner is null)
        {
            skill.Owner = await db.Users.FirstAsync(u => u.Id == skill.OwnerId, ct);
        }

        return skill.ToDetailDto(Store, installed, access);
    }

    private static SkillVersionEntity PickVersion(SkillEntity skill, string? version) =>
        (string.IsNullOrEmpty(version) ? skill.LatestVersion : skill.Versions.FirstOrDefault(v => v.Version == version))
        ?? throw new NotFoundException("Version not found");
}
