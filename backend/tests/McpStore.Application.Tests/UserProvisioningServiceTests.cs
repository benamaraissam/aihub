using McpStore.Application.Auth;
using McpStore.Application.Services;
using McpStore.Application.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace McpStore.Application.Tests;

public sealed class UserProvisioningServiceTests
{
    private static IdentityPrincipal Principal(string username = "alice", string? email = "alice@example.com", bool admin = false) => new()
    {
        Issuer = "https://idp.example.com",
        Subject = "sub-1",
        Username = username,
        DisplayName = "Alice",
        Email = email,
        Roles = admin ? ["admin"] : [],
        IsAdmin = admin,
    };

    [Fact]
    public async Task First_request_creates_the_user_and_repeated_requests_do_not_write()
    {
        await using var db = await TestDb.CreateAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var service = new UserProvisioningService(db.Context, clock);
        var ct = TestContext.Current.CancellationToken;

        var created = await service.UpsertAsync(Principal(), ct);
        created.LastLoginAt.Should().Be(clock.GetUtcNow());
        var firstSeen = created.LastLoginAt;

        clock.Advance(TimeSpan.FromMinutes(1));
        var again = await service.UpsertAsync(Principal(), ct);
        again.Id.Should().Be(created.Id);
        again.LastLoginAt.Should().Be(firstSeen, "an unchanged profile seen a minute later is not written again");
        db.Context.ChangeTracker.HasChanges().Should().BeFalse();

        clock.Advance(UserProvisioningService.LastLoginTouchInterval);
        var later = await service.UpsertAsync(Principal(), ct);
        later.LastLoginAt.Should().Be(clock.GetUtcNow(), "a stale last-seen timestamp is refreshed");
        (await db.Context.Users.AsNoTracking().SingleAsync(ct)).LastLoginAt.Should().Be(clock.GetUtcNow());
    }

    [Fact]
    public async Task Profile_changes_at_the_provider_are_written_immediately()
    {
        await using var db = await TestDb.CreateAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var service = new UserProvisioningService(db.Context, clock);
        var ct = TestContext.Current.CancellationToken;
        await service.UpsertAsync(Principal(), ct);

        clock.Advance(TimeSpan.FromSeconds(10));
        var promoted = await service.UpsertAsync(Principal(email: "alice@corp.example.com", admin: true), ct);

        promoted.IsAdmin.Should().BeTrue();
        promoted.Email.Should().Be("alice@corp.example.com");
        promoted.LastLoginAt.Should().Be(clock.GetUtcNow());
        var stored = await db.Context.Users.AsNoTracking().SingleAsync(ct);
        stored.IsAdmin.Should().BeTrue();
        stored.Email.Should().Be("alice@corp.example.com");
    }

    [Fact]
    public async Task Missing_optional_claims_do_not_erase_stored_values()
    {
        await using var db = await TestDb.CreateAsync();
        var service = new UserProvisioningService(db.Context, TimeProvider.System);
        var ct = TestContext.Current.CancellationToken;
        await service.UpsertAsync(Principal(), ct);

        var user = await service.UpsertAsync(Principal(email: null), ct);

        user.Email.Should().Be("alice@example.com");
    }
}
