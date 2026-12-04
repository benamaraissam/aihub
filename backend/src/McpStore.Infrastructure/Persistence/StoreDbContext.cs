using McpStore.Application.Abstractions;
using McpStore.Domain.Entities;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace McpStore.Infrastructure.Persistence;

/// <summary>EF Core context of the store. Provider-specific subclasses own their migrations.</summary>
public abstract class StoreDbContext(DbContextOptions options) : DbContext(options), IStoreDbContext, IDataProtectionKeyContext
{
    public DbSet<UserEntity> Users => Set<UserEntity>();

    public DbSet<ApiTokenEntity> ApiTokens => Set<ApiTokenEntity>();

    public DbSet<CategoryEntity> Categories => Set<CategoryEntity>();

    public DbSet<ServerEntity> Servers => Set<ServerEntity>();

    public DbSet<ServerVersionEntity> ServerVersions => Set<ServerVersionEntity>();

    public DbSet<ReviewEntity> Reviews => Set<ReviewEntity>();

    public DbSet<InstallEntity> Installs => Set<InstallEntity>();

    public DbSet<SkillEntity> Skills => Set<SkillEntity>();

    public DbSet<SkillVersionEntity> SkillVersions => Set<SkillVersionEntity>();

    public DbSet<SkillFileEntity> SkillFiles => Set<SkillFileEntity>();

    public DbSet<TeamEntity> Teams => Set<TeamEntity>();

    public DbSet<TeamMemberEntity> TeamMembers => Set<TeamMemberEntity>();

    public DbSet<ShareEntity> Shares => Set<ShareEntity>();

    public DbSet<ServerCredentialEntity> ServerCredentials => Set<ServerCredentialEntity>();

    public DbSet<DevOpsConnectionEntity> DevOpsConnections => Set<DevOpsConnectionEntity>();

    public DbSet<CatalogIconEntity> CatalogIcons => Set<CatalogIconEntity>();

    public DbSet<OAuthClientEntity> OAuthClients => Set<OAuthClientEntity>();

    public DbSet<OAuthAuthorizationCodeEntity> OAuthAuthorizationCodes => Set<OAuthAuthorizationCodeEntity>();

    public DbSet<OAuthGrantEntity> OAuthGrants => Set<OAuthGrantEntity>();

    public DbSet<OAuthRefreshTokenEntity> OAuthRefreshTokens => Set<OAuthRefreshTokenEntity>();

    public DbSet<ProviderSignInEntity> ProviderSignIns => Set<ProviderSignInEntity>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(StoreDbContext).Assembly);

        // Ids are generated client-side (Guid.NewGuid in EntityBase): entities discovered through navigations are new.
        foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(t => typeof(Domain.Entities.EntityBase).IsAssignableFrom(t.ClrType)))
        {
            modelBuilder.Entity(entity.ClrType).Property(nameof(Domain.Entities.EntityBase.Id)).ValueGeneratedNever();
        }
    }
}

/// <summary>SQLite flavour (development, tests). DateTimeOffset is stored as sortable binary.</summary>
public sealed class SqliteStoreDbContext(DbContextOptions<SqliteStoreDbContext> options) : StoreDbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<DateTimeOffset>()
            .HaveConversion<Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter>();
    }
}

/// <summary>PostgreSQL flavour (production).</summary>
public sealed class PostgresStoreDbContext(DbContextOptions<PostgresStoreDbContext> options) : StoreDbContext(options);
