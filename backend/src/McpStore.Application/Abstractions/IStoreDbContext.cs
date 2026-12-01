using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Application.Abstractions;

/// <summary>Persistence boundary used by application services (implemented with EF Core in Infrastructure).</summary>
public interface IStoreDbContext
{
    DbSet<UserEntity> Users { get; }

    DbSet<ApiTokenEntity> ApiTokens { get; }

    DbSet<CategoryEntity> Categories { get; }

    DbSet<ServerEntity> Servers { get; }

    DbSet<ServerVersionEntity> ServerVersions { get; }

    DbSet<ReviewEntity> Reviews { get; }

    DbSet<InstallEntity> Installs { get; }

    DbSet<SkillEntity> Skills { get; }

    DbSet<SkillVersionEntity> SkillVersions { get; }

    DbSet<SkillFileEntity> SkillFiles { get; }

    DbSet<TeamEntity> Teams { get; }

    DbSet<TeamMemberEntity> TeamMembers { get; }

    DbSet<ShareEntity> Shares { get; }

    DbSet<ServerCredentialEntity> ServerCredentials { get; }

    DbSet<DevOpsConnectionEntity> DevOpsConnections { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
