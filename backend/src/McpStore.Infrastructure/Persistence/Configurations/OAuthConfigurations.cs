using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace McpStore.Infrastructure.Persistence.Configurations;

internal sealed class OAuthClientConfiguration : IEntityTypeConfiguration<OAuthClientEntity>
{
    public void Configure(EntityTypeBuilder<OAuthClientEntity> b)
    {
        b.ToTable("oauth_clients");
        b.HasIndex(c => c.ClientId).IsUnique();
        b.Property(c => c.ClientId).HasMaxLength(OAuthClientEntity.MaxClientIdLength);
        b.Property(c => c.Name).HasMaxLength(100);
        b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(c => c.RedirectUris).HasJsonConversion();
        b.Property(c => c.SecretHash).HasMaxLength(64);
        b.Property(c => c.ClientUri).HasMaxLength(1024);
        b.Property(c => c.LogoUri).HasMaxLength(1024);
        b.Property(c => c.SoftwareId).HasMaxLength(200);
        b.Property(c => c.SoftwareVersion).HasMaxLength(100);
        b.HasOne<UserEntity>().WithMany().HasForeignKey(c => c.CreatedById).OnDelete(DeleteBehavior.SetNull);
    }
}

internal sealed class OAuthAuthorizationCodeConfiguration : IEntityTypeConfiguration<OAuthAuthorizationCodeEntity>
{
    public void Configure(EntityTypeBuilder<OAuthAuthorizationCodeEntity> b)
    {
        b.ToTable("oauth_authorization_codes");
        b.HasIndex(c => c.CodeHash).IsUnique();
        b.HasIndex(c => c.ExpiresAt);
        b.Property(c => c.CodeHash).HasMaxLength(64);
        b.Property(c => c.RedirectUri).HasMaxLength(2048);
        b.Property(c => c.Resource).HasMaxLength(1024);
        b.Property(c => c.Scope).HasMaxLength(500);
        b.Property(c => c.CodeChallenge).HasMaxLength(128);
        b.Property(c => c.Provider).HasMaxLength(100);
        b.Property(c => c.Roles).HasJsonConversion();
        b.HasOne(c => c.Client).WithMany().HasForeignKey(c => c.OAuthClientId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class OAuthGrantConfiguration : IEntityTypeConfiguration<OAuthGrantEntity>
{
    public void Configure(EntityTypeBuilder<OAuthGrantEntity> b)
    {
        b.ToTable("oauth_grants");
        b.HasIndex(g => g.UserId);
        b.Property(g => g.Resource).HasMaxLength(1024);
        b.Property(g => g.Scope).HasMaxLength(500);
        b.Property(g => g.Provider).HasMaxLength(100);
        b.Property(g => g.RevokedReason).HasMaxLength(200);
        b.Property(g => g.Roles).HasJsonConversion();
        b.HasOne(g => g.Client).WithMany(c => c.Grants).HasForeignKey(g => g.OAuthClientId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(g => g.User).WithMany().HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class OAuthRefreshTokenConfiguration : IEntityTypeConfiguration<OAuthRefreshTokenEntity>
{
    public void Configure(EntityTypeBuilder<OAuthRefreshTokenEntity> b)
    {
        b.ToTable("oauth_refresh_tokens");
        b.HasIndex(t => t.TokenHash).IsUnique();
        b.Property(t => t.TokenHash).HasMaxLength(64);
        b.HasOne(t => t.Grant).WithMany(g => g.RefreshTokens).HasForeignKey(t => t.GrantId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ProviderSignInConfiguration : IEntityTypeConfiguration<ProviderSignInEntity>
{
    public void Configure(EntityTypeBuilder<ProviderSignInEntity> b)
    {
        b.ToTable("provider_sign_ins");
        b.Property(s => s.Id).ValueGeneratedNever();
        b.HasIndex(s => new { s.UserId, s.Provider }).IsUnique();
        b.Property(s => s.Provider).HasMaxLength(100);
        b.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
