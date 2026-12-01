using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace McpStore.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<UserEntity>
{
    public void Configure(EntityTypeBuilder<UserEntity> b)
    {
        b.ToTable("users");
        b.HasIndex(u => new { u.Issuer, u.Subject }).IsUnique();
        b.Property(u => u.Issuer).HasMaxLength(512);
        b.Property(u => u.Subject).HasMaxLength(512);
        b.Property(u => u.Username).HasMaxLength(255);
        b.Property(u => u.DisplayName).HasMaxLength(255);
        b.Property(u => u.Email).HasMaxLength(320);
        b.Property(u => u.AvatarUrl).HasMaxLength(1024);
    }
}

internal sealed class ApiTokenConfiguration : IEntityTypeConfiguration<ApiTokenEntity>
{
    public void Configure(EntityTypeBuilder<ApiTokenEntity> b)
    {
        b.ToTable("api_tokens");
        b.HasIndex(t => t.TokenHash).IsUnique();
        b.Property(t => t.TokenHash).HasMaxLength(64);
        b.Property(t => t.DisplayPrefix).HasMaxLength(12);
        b.Property(t => t.Name).HasMaxLength(100);
        b.Property(t => t.Scopes).HasJsonConversion();
        b.HasOne(t => t.User).WithMany(u => u.ApiTokens).HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<CategoryEntity>
{
    public void Configure(EntityTypeBuilder<CategoryEntity> b)
    {
        b.ToTable("categories");
        b.HasIndex(c => c.Slug).IsUnique();
        b.Property(c => c.Slug).HasMaxLength(64);
        b.Property(c => c.Name).HasMaxLength(100);
        b.Property(c => c.Description).HasMaxLength(500);
        b.Property(c => c.Icon).HasMaxLength(50);
    }
}

internal sealed class ServerConfiguration : IEntityTypeConfiguration<ServerEntity>
{
    public void Configure(EntityTypeBuilder<ServerEntity> b)
    {
        b.ToTable("servers");
        b.HasIndex(s => s.Name).IsUnique();
        b.HasIndex(s => s.Slug).IsUnique();
        b.HasIndex(s => s.Status);
        b.Property(s => s.Name).HasMaxLength(200);
        b.Property(s => s.Slug).HasMaxLength(200);
        b.Property(s => s.Title).HasMaxLength(200);
        b.Property(s => s.Summary).HasMaxLength(500);
        b.Property(s => s.IconUrl).HasMaxLength(1024);
        b.Property(s => s.Homepage).HasMaxLength(1024);
        b.Property(s => s.RepositoryUrl).HasMaxLength(1024);
        b.Property(s => s.License).HasMaxLength(100);
        b.Property(s => s.ModerationNote).HasMaxLength(1000);
        b.Property(s => s.Tags).HasJsonConversion();
        b.Property(s => s.TagIndex).HasMaxLength(2000);
        b.Property(s => s.OAuthMetadata).HasNullableJsonConversion();
        b.Property(s => s.Connection).HasNullableJsonConversion();
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.AuthType).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Visibility).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Domain.Enums.Visibility.Public).HasSentinel(Domain.Enums.Visibility.Public);
        b.Ignore(s => s.LatestVersion);
        b.HasOne(s => s.Category).WithMany().HasForeignKey(s => s.CategoryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(s => s.Owner).WithMany().HasForeignKey(s => s.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(s => s.Versions).WithOne(v => v.Server).HasForeignKey(v => v.ServerId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(s => s.Reviews).WithOne(r => r.Server).HasForeignKey(r => r.ServerId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ServerVersionConfiguration : IEntityTypeConfiguration<ServerVersionEntity>
{
    public void Configure(EntityTypeBuilder<ServerVersionEntity> b)
    {
        b.ToTable("server_versions");
        b.HasIndex(v => new { v.ServerId, v.Version }).IsUnique();
        b.Property(v => v.Version).HasMaxLength(50);
        b.Property(v => v.PackageIdentifier).HasMaxLength(300);
        b.Property(v => v.RemoteUrl).HasMaxLength(1024);
        b.Property(v => v.RuntimeHint).HasMaxLength(50);
        b.Property(v => v.Transport).HasConversion<string>().HasMaxLength(20);
        b.Property(v => v.RegistryType).HasConversion<string>().HasMaxLength(20);
        b.Property(v => v.RunArgs).HasJsonConversion();
        b.Property(v => v.EnvVars).HasJsonConversion();
        b.Property(v => v.Headers).HasJsonConversion();
        b.Property(v => v.Tools).HasJsonConversion();
        b.Property(v => v.Resources).HasJsonConversion();
        b.Property(v => v.Prompts).HasJsonConversion();
        b.Property(v => v.BundledSkills).HasJsonConversion();
        b.Ignore(v => v.IsRemote);
    }
}

internal sealed class ReviewConfiguration : IEntityTypeConfiguration<ReviewEntity>
{
    public void Configure(EntityTypeBuilder<ReviewEntity> b)
    {
        b.ToTable("reviews");
        b.HasIndex(r => new { r.ServerId, r.UserId }).IsUnique();
        b.Property(r => r.Title).HasMaxLength(200);
        b.Property(r => r.Body).HasMaxLength(4000);
        b.HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class InstallConfiguration : IEntityTypeConfiguration<InstallEntity>
{
    public void Configure(EntityTypeBuilder<InstallEntity> b)
    {
        b.ToTable("installs");
        b.HasIndex(i => new { i.UserId, i.TargetType, i.TargetId }).IsUnique();
        b.HasIndex(i => i.TargetId);
        b.Property(i => i.TargetType).HasConversion<string>().HasMaxLength(10);
        b.HasOne<UserEntity>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SkillConfiguration : IEntityTypeConfiguration<SkillEntity>
{
    public void Configure(EntityTypeBuilder<SkillEntity> b)
    {
        b.ToTable("skills");
        b.HasIndex(s => s.Name).IsUnique();
        b.HasIndex(s => s.Status);
        b.Property(s => s.Name).HasMaxLength(64);
        b.Property(s => s.Description).HasMaxLength(1024);
        b.Property(s => s.License).HasMaxLength(100);
        b.Property(s => s.Source).HasNullableJsonConversion();
        b.Property(s => s.RepositoryUrl).HasMaxLength(1024);
        b.Property(s => s.ModerationNote).HasMaxLength(1000);
        b.Property(s => s.Tags).HasJsonConversion();
        b.Property(s => s.TagIndex).HasMaxLength(2000);
        b.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(s => s.Visibility).HasConversion<string>().HasMaxLength(20).HasDefaultValue(Domain.Enums.Visibility.Public).HasSentinel(Domain.Enums.Visibility.Public);
        b.Ignore(s => s.LatestVersion);
        b.HasOne(s => s.Category).WithMany().HasForeignKey(s => s.CategoryId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(s => s.Owner).WithMany().HasForeignKey(s => s.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(s => s.Versions).WithOne(v => v.Skill).HasForeignKey(v => v.SkillId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SkillVersionConfiguration : IEntityTypeConfiguration<SkillVersionEntity>
{
    public void Configure(EntityTypeBuilder<SkillVersionEntity> b)
    {
        b.ToTable("skill_versions");
        b.HasIndex(v => new { v.SkillId, v.Version }).IsUnique();
        b.Property(v => v.Version).HasMaxLength(50);
        b.Property(v => v.Compatibility).HasMaxLength(500);
        b.Property(v => v.Frontmatter).HasJsonConversion(static () => new System.Text.Json.Nodes.JsonObject());
        b.Property(v => v.AllowedTools).HasJsonConversion();
        b.HasMany(v => v.Files).WithOne(f => f.Version).HasForeignKey(f => f.VersionId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SkillFileConfiguration : IEntityTypeConfiguration<SkillFileEntity>
{
    public void Configure(EntityTypeBuilder<SkillFileEntity> b)
    {
        b.ToTable("skill_files");
        b.HasIndex(f => new { f.VersionId, f.Path }).IsUnique();
        b.Property(f => f.Path).HasMaxLength(512);
    }
}


internal sealed class TeamConfiguration : IEntityTypeConfiguration<TeamEntity>
{
    public void Configure(EntityTypeBuilder<TeamEntity> b)
    {
        b.ToTable("teams");
        b.HasIndex(t => t.Slug).IsUnique();
        b.HasIndex(t => t.Name).IsUnique();
        b.Property(t => t.Name).HasMaxLength(100);
        b.Property(t => t.Slug).HasMaxLength(100);
        b.Property(t => t.Description).HasMaxLength(500);
        b.HasMany(t => t.Members).WithOne(m => m.Team).HasForeignKey(m => m.TeamId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class TeamMemberConfiguration : IEntityTypeConfiguration<TeamMemberEntity>
{
    public void Configure(EntityTypeBuilder<TeamMemberEntity> b)
    {
        b.ToTable("team_members");
        b.HasIndex(m => new { m.TeamId, m.UserId }).IsUnique();
        b.HasIndex(m => m.UserId);
        b.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ShareConfiguration : IEntityTypeConfiguration<ShareEntity>
{
    public void Configure(EntityTypeBuilder<ShareEntity> b)
    {
        b.ToTable("shares", t =>
        {
            t.HasCheckConstraint("ck_shares_target", "(\"ServerId\" IS NULL) <> (\"SkillId\" IS NULL)");
            t.HasCheckConstraint("ck_shares_principal", "(\"UserId\" IS NULL) <> (\"TeamId\" IS NULL)");
        });
        b.HasIndex(s => new { s.ServerId, s.UserId, s.TeamId }).IsUnique();
        b.HasIndex(s => new { s.SkillId, s.UserId, s.TeamId }).IsUnique();
        b.HasIndex(s => s.UserId);
        b.HasIndex(s => s.TeamId);
        b.Property(s => s.Role).HasConversion<string>().HasMaxLength(20);
        b.HasOne(s => s.Server).WithMany().HasForeignKey(s => s.ServerId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(s => s.Skill).WithMany().HasForeignKey(s => s.SkillId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(s => s.Team).WithMany().HasForeignKey(s => s.TeamId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<UserEntity>().WithMany().HasForeignKey(s => s.CreatedById).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class CatalogIconConfiguration : IEntityTypeConfiguration<CatalogIconEntity>
{
    public void Configure(EntityTypeBuilder<CatalogIconEntity> b)
    {
        b.ToTable("catalog_icons");
        b.Property(i => i.ContentType).HasMaxLength(50);
    }
}

internal sealed class DevOpsConnectionConfiguration : IEntityTypeConfiguration<DevOpsConnectionEntity>
{
    public void Configure(EntityTypeBuilder<DevOpsConnectionEntity> b)
    {
        b.ToTable("devops_connections");
        b.HasIndex(c => c.UserId).IsUnique();
        b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.Organization).HasMaxLength(200);
        b.Property(c => c.AccountName).HasMaxLength(200);
        b.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ServerCredentialConfiguration : IEntityTypeConfiguration<ServerCredentialEntity>
{
    public void Configure(EntityTypeBuilder<ServerCredentialEntity> b)
    {
        b.ToTable("server_credentials");
        b.HasIndex(c => new { c.ServerId, c.UserId }).IsUnique();
        b.HasIndex(c => c.UserId);
        b.HasOne(c => c.Server).WithMany().HasForeignKey(c => c.ServerId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
