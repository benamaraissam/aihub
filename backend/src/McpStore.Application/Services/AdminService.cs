using FluentValidation;
using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Application.Validation;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ValidationException = McpStore.Application.Exceptions.ValidationException;

namespace McpStore.Application.Services;

/// <summary>Moderation, statistics and user listing (callers are authorised by the API's Admin policy).</summary>
internal sealed class AdminService(
    IStoreDbContext db,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock,
    IValidator<ModerationRequest> moderationValidator,
    ISecretProtector secrets,
    IGatewayRuntime gateway) : IAdminService
{
    public async Task<StatsDto> StatsAsync(CancellationToken cancellationToken = default) => new(
        await db.Servers.CountAsync(cancellationToken),
        await db.Servers.CountAsync(s => s.Status == PublicationStatus.Pending, cancellationToken),
        await db.Skills.CountAsync(cancellationToken),
        await db.Skills.CountAsync(s => s.Status == PublicationStatus.Pending, cancellationToken),
        await db.Users.CountAsync(cancellationToken),
        await db.Installs.CountAsync(cancellationToken));

    public async Task<ModerationQueueDto> QueueAsync(PublicationStatus status, CancellationToken cancellationToken = default)
    {
        var servers = await db.ServersWithDetails().Where(s => s.Status == status).OrderBy(s => s.CreatedAt).ToListAsync(cancellationToken);
        var skills = await db.SkillsWithDetails().Where(s => s.Status == status).OrderBy(s => s.CreatedAt).ToListAsync(cancellationToken);
        return new ModerationQueueDto(
            servers.Select(s => s.ToSummaryDto(storeOptions.Value)).ToList(),
            skills.Select(s => s.ToSummaryDto(storeOptions.Value)).ToList());
    }

    public async Task<ServerSummaryDto> ModerateServerAsync(Guid serverId, ModerationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await moderationValidator.EnsureValidAsync(request, cancellationToken);
        var server = await db.ServersWithDetails().FirstOrDefaultAsync(s => s.Id == serverId, cancellationToken)
            ?? throw new NotFoundException("Server not found");
        server.Status = request.Status;
        server.ModerationNote = request.Note;
        if (request.IsFeatured is { } featured)
        {
            server.IsFeatured = featured;
        }

        if (request.IsVerified is { } verified)
        {
            server.IsVerified = verified;
        }

        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return server.ToSummaryDto(storeOptions.Value);
    }

    public async Task<SkillSummaryDto> ModerateSkillAsync(Guid skillId, ModerationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await moderationValidator.EnsureValidAsync(request, cancellationToken);
        var skill = await db.SkillsWithDetails().FirstOrDefaultAsync(s => s.Id == skillId, cancellationToken)
            ?? throw new NotFoundException("Skill not found");
        skill.Status = request.Status;
        skill.ModerationNote = request.Note;
        if (request.IsFeatured is { } featured)
        {
            skill.IsFeatured = featured;
        }

        skill.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return skill.ToSummaryDto(storeOptions.Value);
    }

    public async Task<IReadOnlyList<UserDto>> UsersAsync(CancellationToken cancellationToken = default)
    {
        var users = await db.Users.OrderByDescending(u => u.CreatedAt).Take(200).ToListAsync(cancellationToken);
        return users.Select(u => u.ToDto()).ToList();
    }

    public async Task<MyInstallsDto> InstallsForAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var installs = await db.Installs.Where(i => i.UserId == userId).ToListAsync(cancellationToken);
        var serverIds = installs.Where(i => i.TargetType == InstallTarget.Server).Select(i => i.TargetId).ToList();
        var skillIds = installs.Where(i => i.TargetType == InstallTarget.Skill).Select(i => i.TargetId).ToList();
        var servers = serverIds.Count == 0 ? [] : await db.ServersWithDetails().Where(s => serverIds.Contains(s.Id)).ToListAsync(cancellationToken);
        var skills = skillIds.Count == 0 ? [] : await db.SkillsWithDetails().Where(s => skillIds.Contains(s.Id)).ToListAsync(cancellationToken);
        return new MyInstallsDto(
            servers.Select(s => s.ToSummaryDto(storeOptions.Value)).ToList(),
            skills.Select(s => s.ToSummaryDto(storeOptions.Value)).ToList());
    }

    public async Task<GatewayConfigDto> GetGatewayAsync(Guid serverId, CancellationToken cancellationToken = default)
    {
        var server = await db.Servers.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Id == serverId, cancellationToken)
            ?? throw new NotFoundException("Server not found");
        return GatewayDto(server);
    }

    public async Task<GatewayConfigDto> ConfigureGatewayAsync(Guid serverId, GatewayConfigRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var server = await db.Servers.Include(s => s.Versions).FirstOrDefaultAsync(s => s.Id == serverId, cancellationToken)
            ?? throw new NotFoundException("Server not found");
        foreach (var key in request.Env.Keys)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 200 || key.Any(c => char.IsWhiteSpace(c) || c == '=' || c == ':'))
            {
                throw new ValidationException($"Invalid variable or header name '{key}'", new Dictionary<string, string[]> { ["env"] = [$"Invalid name '{key}'"] });
            }
        }

        var values = new Dictionary<string, string>(secrets.Unprotect(server.GatewaySecretsProtected), StringComparer.Ordinal);
        foreach (var (key, value) in request.Env)
        {
            values[key] = value;
        }

        foreach (var key in request.RemoveEnv)
        {
            values.Remove(key);
        }

        server.GatewaySecretsProtected = values.Count == 0 ? null : secrets.Protect(values);
        server.GatewayEnabled = request.Enabled;
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        await gateway.EvictAsync(server.Slug);
        return GatewayDto(server);
    }

    private GatewayConfigDto GatewayDto(Domain.Entities.ServerEntity server)
    {
        var status = gateway.Status(server.Slug);
        var keys = secrets.Unprotect(server.GatewaySecretsProtected).Keys.Order(StringComparer.Ordinal).ToList();
        var kind = server.LatestVersion?.IsRemote == true ? "remote" : "stdio";
        return new GatewayConfigDto(
            server.GatewayEnabled,
            server.GatewayEnabled ? storeOptions.Value.GatewayUrl(server.Slug) : null,
            keys,
            status.Running,
            status.Error,
            status.Tools,
            kind);
    }
}
