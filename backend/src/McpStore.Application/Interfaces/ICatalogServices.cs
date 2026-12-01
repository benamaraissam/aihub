using McpStore.Application.DTOs;
using McpStore.Domain.Enums;

namespace McpStore.Application.Interfaces;

/// <summary>Query parameters of the server listing.</summary>
public sealed record ServerQuery(
    string? Q = null,
    string? Category = null,
    string? Tag = null,
    string? Auth = null,
    string? Transport = null,
    string Sort = "popular",
    int Page = 1,
    int PageSize = 24,
    bool? Gateway = null);

/// <summary>Query parameters of the skill listing.</summary>
public sealed record SkillQuery(
    string? Q = null,
    string? Category = null,
    string? Tag = null,
    string Sort = "popular",
    int Page = 1,
    int PageSize = 24);

/// <summary>A downloadable file.</summary>
public sealed record FileDownload(byte[] Content, string ContentType, string FileName);

public interface ICatalogService
{
    Task<IReadOnlyList<CategoryDto>> CategoriesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TagCountDto>> TagsAsync(CancellationToken cancellationToken = default);
}

public interface IServerService
{
    Task<PageDto<ServerSummaryDto>> ListAsync(ServerQuery query, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ServerSummaryDto>> FeaturedAsync(CancellationToken cancellationToken = default);

    Task<ServerDetailDto> GetAsync(string idOrSlug, CancellationToken cancellationToken = default);

    Task<ServerDetailDto> CreateAsync(ServerCreateRequest request, CancellationToken cancellationToken = default);

    Task<ServerDetailDto> UpdateAsync(string idOrSlug, ServerUpdateRequest request, CancellationToken cancellationToken = default);

    Task DeleteAsync(string idOrSlug, CancellationToken cancellationToken = default);

    Task<ServerVersionDto> AddVersionAsync(string idOrSlug, ServerVersionRequest request, CancellationToken cancellationToken = default);

    Task<System.Text.Json.Nodes.JsonObject> ServerJsonAsync(string idOrSlug, string? version, CancellationToken cancellationToken = default);

    Task<System.Text.Json.Nodes.JsonObject> ConfigsAsync(string idOrSlug, string? version, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SkillSummaryDto>> BundledSkillsAsync(string idOrSlug, CancellationToken cancellationToken = default);

    /// <summary>Replaces the skills bundled with the latest version, in place (owner, managers, admins).</summary>
    Task<IReadOnlyList<SkillSummaryDto>> SetBundledSkillsAsync(string idOrSlug, BundledSkillsRequest request, CancellationToken cancellationToken = default);

    Task<InstallResultDto> InstallAsync(string idOrSlug, bool install, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReviewDto>> ReviewsAsync(string idOrSlug, CancellationToken cancellationToken = default);

    Task<ReviewDto> UpsertReviewAsync(string idOrSlug, ReviewRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ServerSummaryDto>> MineAsync(CancellationToken cancellationToken = default);
}

public interface ISkillService
{
    Task<PageDto<SkillSummaryDto>> ListAsync(SkillQuery query, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SkillSummaryDto>> FeaturedAsync(CancellationToken cancellationToken = default);

    SkillValidationResultDto Validate(SkillPublishRequest request);

    Task<SkillDetailDto> PublishAsync(SkillPublishRequest request, CancellationToken cancellationToken = default);

    Task<SkillDetailDto> PublishZipAsync(Stream archive, SkillPublishRequest metadata, CancellationToken cancellationToken = default);

    Task<SkillDetailDto> GetAsync(string idOrName, CancellationToken cancellationToken = default);

    Task<SkillDetailDto> UpdateAsync(string idOrName, SkillUpdateRequest request, CancellationToken cancellationToken = default);

    Task DeleteAsync(string idOrName, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SkillVersionDto>> VersionsAsync(string idOrName, CancellationToken cancellationToken = default);

    Task<string> SkillMarkdownAsync(string idOrName, string? version, CancellationToken cancellationToken = default);

    Task<SkillFileContentDto> FileAsync(string idOrName, string path, string? version, CancellationToken cancellationToken = default);

    Task<FileDownload> DownloadAsync(string idOrName, string? version, CancellationToken cancellationToken = default);

    Task<InstallResultDto> InstallAsync(string idOrName, bool install, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SkillSummaryDto>> MineAsync(CancellationToken cancellationToken = default);
}

public interface IAdminService
{
    Task<StatsDto> StatsAsync(CancellationToken cancellationToken = default);

    Task<ModerationQueueDto> QueueAsync(PublicationStatus status, CancellationToken cancellationToken = default);

    Task<ServerSummaryDto> ModerateServerAsync(Guid serverId, ModerationRequest request, CancellationToken cancellationToken = default);

    Task<SkillSummaryDto> ModerateSkillAsync(Guid skillId, ModerationRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserDto>> UsersAsync(CancellationToken cancellationToken = default);

    Task<MyInstallsDto> InstallsForAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<GatewayConfigDto> GetGatewayAsync(Guid serverId, CancellationToken cancellationToken = default);

    Task<GatewayConfigDto> ConfigureGatewayAsync(Guid serverId, GatewayConfigRequest request, CancellationToken cancellationToken = default);
}
