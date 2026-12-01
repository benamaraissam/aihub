using FluentValidation;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Validation;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using Microsoft.EntityFrameworkCore;
using ValidationException = McpStore.Application.Exceptions.ValidationException;

namespace McpStore.Application.Services;

internal sealed class ShareService(IStoreDbContext db, ICurrentUser currentUser, TimeProvider clock) : IShareService
{
    public async Task<IReadOnlyList<ShareDto>> ListAsync(InstallTarget kind, string idOrName, CancellationToken cancellationToken = default)
    {
        var target = await TargetAsync(kind, idOrName, cancellationToken);
        var shares = await Query(target).Include(s => s.User).Include(s => s.Team).ThenInclude(t => t!.Members)
            .OrderBy(s => s.CreatedAt).ToListAsync(cancellationToken);
        return shares.Select(ToDto).ToList();
    }

    public async Task<ShareDto> UpsertAsync(InstallTarget kind, string idOrName, ShareRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var target = await TargetAsync(kind, idOrName, cancellationToken);
        if ((request.UserId is null) == (request.TeamId is null))
        {
            throw Invalid("principal", "Set exactly one of user_id or team_id");
        }

        if (!Enum.IsDefined(request.Role))
        {
            throw Invalid("role", "Role must be viewer or manager");
        }

        if (request.UserId is { } userId)
        {
            if (!await db.Users.AnyAsync(u => u.Id == userId, cancellationToken))
            {
                throw Invalid("user_id", "Unknown user");
            }

            if (userId == target.OwnerId)
            {
                throw Invalid("user_id", "The owner already has full access");
            }
        }
        else if (!await db.Teams.AnyAsync(t => t.Id == request.TeamId, cancellationToken))
        {
            throw Invalid("team_id", "Unknown team");
        }

        var share = await Query(target).FirstOrDefaultAsync(s => s.UserId == request.UserId && s.TeamId == request.TeamId, cancellationToken);
        if (share is null)
        {
            share = new ShareEntity
            {
                ServerId = target.ServerId,
                SkillId = target.SkillId,
                UserId = request.UserId,
                TeamId = request.TeamId,
                CreatedById = currentUser.UserId,
                CreatedAt = clock.GetUtcNow(),
            };
            db.Shares.Add(share);
        }

        share.Role = request.Role;
        await db.SaveChangesAsync(cancellationToken);
        var saved = await db.Shares.Include(s => s.User).Include(s => s.Team).ThenInclude(t => t!.Members)
            .FirstAsync(s => s.Id == share.Id, cancellationToken);
        return ToDto(saved);
    }

    public async Task RemoveAsync(InstallTarget kind, string idOrName, Guid shareId, CancellationToken cancellationToken = default)
    {
        var target = await TargetAsync(kind, idOrName, cancellationToken);
        var share = await Query(target).FirstOrDefaultAsync(s => s.Id == shareId, cancellationToken)
            ?? throw new NotFoundException("Share not found");
        db.Shares.Remove(share);
        await db.SaveChangesAsync(cancellationToken);
    }

    private IQueryable<ShareEntity> Query(Target target) =>
        target.ServerId is { } serverId ? db.Shares.Where(s => s.ServerId == serverId) : db.Shares.Where(s => s.SkillId == target.SkillId);

    private async Task<Target> TargetAsync(InstallTarget kind, string idOrName, CancellationToken ct)
    {
        currentUser.RequireUserId();
        var viewer = await db.ViewerAsync(currentUser, ct);
        if (kind == InstallTarget.Server)
        {
            var server = await db.FindServerAsync(idOrName, ct);
            (await db.AccessAsync(viewer, server, ct)).Ensure(AccessLevel.Manager, "Server not found");
            return new Target(server.Id, null, server.OwnerId);
        }

        var skill = await db.FindSkillAsync(idOrName, ct);
        (await db.AccessAsync(viewer, skill, ct)).Ensure(AccessLevel.Manager, "Skill not found");
        return new Target(null, skill.Id, skill.OwnerId);
    }

    private ShareDto ToDto(ShareEntity s) => new()
    {
        Id = s.Id,
        Role = s.Role,
        User = s.User?.ToDto(),
        Team = s.Team is null ? null : TeamService.ToDto(s.Team, currentUser.UserId),
        CreatedAt = s.CreatedAt,
    };

    private static ValidationException Invalid(string field, string message) =>
        new(message, new Dictionary<string, string[]> { [field] = [message] });

    private sealed record Target(Guid? ServerId, Guid? SkillId, Guid OwnerId);
}

internal sealed class TeamService(IStoreDbContext db, ICurrentUser currentUser, TimeProvider clock, IValidator<TeamRequest> validator) : ITeamService
{
    public async Task<IReadOnlyList<TeamDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        currentUser.RequireUserId();
        var teams = await db.Teams.Include(t => t.Members).OrderBy(t => t.Name).ToListAsync(cancellationToken);
        return teams.Select(t => ToDto(t, currentUser.UserId)).ToList();
    }

    public async Task<TeamDetailDto> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        currentUser.RequireUserId();
        return Detail(await LoadAsync(id, cancellationToken));
    }

    public async Task<TeamDetailDto> CreateAsync(TeamRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAdmin();
        await validator.EnsureValidAsync(request, cancellationToken);
        var name = request.Name.Trim();
        var slug = Naming.Slugify(name);
        if (await db.Teams.AnyAsync(t => t.Name == name || t.Slug == slug, cancellationToken))
        {
            throw new ConflictException("A team with this name already exists");
        }

        var team = new TeamEntity { Name = name, Slug = slug, Description = Clean(request.Description), CreatedAt = clock.GetUtcNow() };
        db.Teams.Add(team);
        await db.SaveChangesAsync(cancellationToken);
        return Detail(team);
    }

    public async Task<TeamDetailDto> UpdateAsync(Guid id, TeamRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureAdmin();
        await validator.EnsureValidAsync(request, cancellationToken);
        var team = await LoadAsync(id, cancellationToken);
        var name = request.Name.Trim();
        var slug = Naming.Slugify(name);
        if (await db.Teams.AnyAsync(t => t.Id != id && (t.Name == name || t.Slug == slug), cancellationToken))
        {
            throw new ConflictException("A team with this name already exists");
        }

        team.Name = name;
        team.Slug = slug;
        team.Description = Clean(request.Description);
        await db.SaveChangesAsync(cancellationToken);
        return Detail(team);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        var team = await LoadAsync(id, cancellationToken);
        db.Teams.Remove(team);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<TeamDetailDto> AddMemberAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        var team = await LoadAsync(id, cancellationToken);
        if (!await db.Users.AnyAsync(u => u.Id == userId, cancellationToken))
        {
            throw new ValidationException("Unknown user", new Dictionary<string, string[]> { ["user_id"] = ["Unknown user"] });
        }

        if (team.Members.All(m => m.UserId != userId))
        {
            var member = new TeamMemberEntity { TeamId = team.Id, UserId = userId, CreatedAt = clock.GetUtcNow() };
            db.TeamMembers.Add(member);
            await db.SaveChangesAsync(cancellationToken);
        }

        return Detail(await LoadAsync(id, cancellationToken));
    }

    public async Task<TeamDetailDto> RemoveMemberAsync(Guid id, Guid userId, CancellationToken cancellationToken = default)
    {
        EnsureAdmin();
        var team = await LoadAsync(id, cancellationToken);
        var member = team.Members.FirstOrDefault(m => m.UserId == userId) ?? throw new NotFoundException("Member not found");
        db.TeamMembers.Remove(member);
        await db.SaveChangesAsync(cancellationToken);
        return Detail(await LoadAsync(id, cancellationToken));
    }

    public async Task<IReadOnlyList<UserDto>> SearchUsersAsync(string? query, CancellationToken cancellationToken = default)
    {
        currentUser.RequireUserId();
        var q = db.Users.AsQueryable();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var like = CatalogQueries.Like(query);
            q = q.Where(u => EF.Functions.Like(u.Username.ToLower(), like, "\\")
                || (u.DisplayName != null && EF.Functions.Like(u.DisplayName.ToLower(), like, "\\"))
                || (u.Email != null && EF.Functions.Like(u.Email.ToLower(), like, "\\")));
        }

        var users = await q.OrderBy(u => u.Username).Take(20).ToListAsync(cancellationToken);
        return users.Select(u => u.ToDto()).ToList();
    }

    internal static TeamDto ToDto(TeamEntity t, Guid? me) => new()
    {
        Id = t.Id,
        Name = t.Name,
        Slug = t.Slug,
        Description = t.Description,
        MemberCount = t.Members.Count,
        IsMember = me is { } uid && t.Members.Any(m => m.UserId == uid),
    };

    private TeamDetailDto Detail(TeamEntity t)
    {
        var summary = ToDto(t, currentUser.UserId);
        return new TeamDetailDto
        {
            Id = summary.Id,
            Name = summary.Name,
            Slug = summary.Slug,
            Description = summary.Description,
            MemberCount = summary.MemberCount,
            IsMember = summary.IsMember,
            Members = t.Members.Where(m => m.User is not null).Select(m => m.User!).OrderBy(u => u.Username, StringComparer.Ordinal).Select(u => u.ToDto()).ToList(),
        };
    }

    private async Task<TeamEntity> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Teams.Include(t => t.Members).ThenInclude(m => m.User).FirstOrDefaultAsync(t => t.Id == id, ct)
        ?? throw new NotFoundException("Team not found");

    private void EnsureAdmin()
    {
        currentUser.RequireUserId();
        if (!currentUser.IsAdmin)
        {
            throw new ForbiddenException("Only admins manage teams");
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal sealed class TeamRequestValidator : AbstractValidator<TeamRequest>
{
    public TeamRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(100);
        RuleFor(r => r.Description).MaximumLength(500);
    }
}
