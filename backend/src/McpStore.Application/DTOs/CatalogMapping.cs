using McpStore.Application.Options;
using McpStore.Domain.Enums;
using McpStore.Domain.Entities;

namespace McpStore.Application.DTOs;

public static partial class Mapping
{
    public static CategoryDto ToDto(this CategoryEntity category, int serverCount = 0, int skillCount = 0)
    {
        ArgumentNullException.ThrowIfNull(category);
        return new CategoryDto
        {
            Id = category.Id,
            Slug = category.Slug,
            Name = category.Name,
            Description = category.Description,
            Icon = category.Icon,
            ServerCount = serverCount,
            SkillCount = skillCount,
        };
    }

    public static ServerVersionDto ToDto(this ServerVersionEntity v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new ServerVersionDto
        {
            Id = v.Id,
            Version = v.Version,
            Changelog = v.Changelog,
            IsLatest = v.IsLatest,
            Transport = v.Transport,
            RegistryType = v.RegistryType,
            PackageIdentifier = v.PackageIdentifier,
            RemoteUrl = v.RemoteUrl,
            RuntimeHint = v.RuntimeHint,
            RunArgs = v.RunArgs,
            EnvVars = v.EnvVars,
            Headers = v.Headers,
            Tools = v.Tools,
            Resources = v.Resources,
            Prompts = v.Prompts,
            BundledSkills = v.BundledSkills,
            CreatedAt = v.CreatedAt,
        };
    }

    public static ServerSummaryDto ToSummaryDto(this ServerEntity s, StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(store);
        return new ServerSummaryDto
        {
            Id = s.Id,
            Name = s.Name,
            Slug = s.Slug,
            Title = s.Title,
            Summary = s.Summary,
            IconUrl = s.IconId is { } iconId ? store.IconUrl(iconId) : s.IconUrl,
            Tags = s.Tags,
            AuthType = s.AuthType,
            Status = s.Status,
            IsFeatured = s.IsFeatured,
            IsVerified = s.IsVerified,
            GatewayEnabled = s.GatewayEnabled,
            GatewayUrl = s.GatewayEnabled ? store.GatewayUrl(s.Slug) : null,
            Visibility = s.Visibility,
            InstallCount = s.InstallCount,
            RatingAvg = s.RatingAvg,
            RatingCount = s.RatingCount,
            UpdatedAt = s.UpdatedAt,
            Category = s.Category?.ToDto(),
            Owner = s.Owner!.ToDto(),
            LatestVersion = s.LatestVersion?.ToDto(),
        };
    }

    public static ServerDetailDto ToDetailDto(this ServerEntity s, StoreOptions store, bool installed, AccessLevel access = AccessLevel.Viewer)
    {
        var summary = s.ToSummaryDto(store);
        return new ServerDetailDto
        {
            Id = summary.Id,
            Name = summary.Name,
            Slug = summary.Slug,
            Title = summary.Title,
            Summary = summary.Summary,
            IconUrl = summary.IconUrl,
            Tags = summary.Tags,
            AuthType = summary.AuthType,
            Status = summary.Status,
            IsFeatured = summary.IsFeatured,
            IsVerified = summary.IsVerified,
            GatewayEnabled = summary.GatewayEnabled,
            GatewayUrl = summary.GatewayUrl,
            Visibility = summary.Visibility,
            InstallCount = summary.InstallCount,
            RatingAvg = summary.RatingAvg,
            RatingCount = summary.RatingCount,
            UpdatedAt = summary.UpdatedAt,
            Category = summary.Category,
            Owner = summary.Owner,
            LatestVersion = summary.LatestVersion,
            Readme = s.Readme,
            Homepage = s.Homepage,
            RepositoryUrl = s.RepositoryUrl,
            License = s.License,
            OauthMetadata = s.OAuthMetadata,
            ModerationNote = s.ModerationNote,
            CreatedAt = s.CreatedAt,
            Versions = s.Versions.OrderByDescending(v => v.CreatedAt).Select(v => v.ToDto()).ToList(),
            Installed = installed,
            Access = access,
        };
    }

    public static ReviewDto ToDto(this ReviewEntity r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new ReviewDto { Id = r.Id, Rating = r.Rating, Title = r.Title, Body = r.Body, CreatedAt = r.CreatedAt, User = r.User!.ToDto() };
    }

    public static SkillFileDto ToDto(this SkillFileEntity f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return new SkillFileDto { Id = f.Id, Path = f.Path, Size = f.Size, IsBinary = f.IsBinary, Executable = f.Executable };
    }

    public static SkillVersionDto ToDto(this SkillVersionEntity v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new SkillVersionDto
        {
            Id = v.Id,
            Version = v.Version,
            IsLatest = v.IsLatest,
            Changelog = v.Changelog,
            Frontmatter = v.Frontmatter,
            AllowedTools = v.AllowedTools,
            Compatibility = v.Compatibility,
            TotalBytes = v.TotalBytes,
            CreatedAt = v.CreatedAt,
            Files = v.Files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => f.ToDto()).ToList(),
        };
    }

    public static SkillSummaryDto ToSummaryDto(this SkillEntity s, StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(store);
        return new SkillSummaryDto
        {
            Id = s.Id,
            Name = s.Name,
            Description = s.Description,
            IconUrl = s.IconId is { } iconId ? store.IconUrl(iconId) : null,
            License = s.License,
            Tags = s.Tags,
            Status = s.Status,
            Visibility = s.Visibility,
            IsFeatured = s.IsFeatured,
            InstallCount = s.InstallCount,
            UpdatedAt = s.UpdatedAt,
            Category = s.Category?.ToDto(),
            Owner = s.Owner!.ToDto(),
            LatestVersion = s.LatestVersion?.ToDto(),
        };
    }

    public static SkillDetailDto ToDetailDto(this SkillEntity s, StoreOptions store, bool installed, AccessLevel access = AccessLevel.Viewer)
    {
        var summary = s.ToSummaryDto(store);
        return new SkillDetailDto
        {
            Id = summary.Id,
            Name = summary.Name,
            Description = summary.Description,
            IconUrl = summary.IconUrl,
            License = summary.License,
            Tags = summary.Tags,
            Status = summary.Status,
            Visibility = summary.Visibility,
            IsFeatured = summary.IsFeatured,
            InstallCount = summary.InstallCount,
            UpdatedAt = summary.UpdatedAt,
            Category = summary.Category,
            Owner = summary.Owner,
            LatestVersion = summary.LatestVersion,
            RepositoryUrl = s.RepositoryUrl,
            ModerationNote = s.ModerationNote,
            CreatedAt = s.CreatedAt,
            BodyMarkdown = s.LatestVersion?.BodyMarkdown ?? string.Empty,
            Versions = s.Versions.OrderByDescending(v => v.CreatedAt).Select(v => v.ToDto()).ToList(),
            Installed = installed,
            Access = access,
            Source = s.Source is { } src
                ? new SkillSourceDto(
                    src.Provider, src.Organization, src.Project, src.RepositoryName, src.Branch, src.Path, src.LastCommit, src.AutoUpdate,
                    src.LastSyncAt, access >= AccessLevel.Manager ? src.LastError : null,
                    $"https://dev.azure.com/{Uri.EscapeDataString(src.Organization)}/{Uri.EscapeDataString(src.Project)}/_git/{Uri.EscapeDataString(src.RepositoryName)}?path={Uri.EscapeDataString(src.Path)}&version=GB{Uri.EscapeDataString(src.Branch)}")
                : null,
        };
    }
}
