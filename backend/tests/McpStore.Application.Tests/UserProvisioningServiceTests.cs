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

    [Fact]
    public async Task An_entra_account_keyed_by_its_former_sub_is_kept_and_moved_to_the_object_id()
    {
        await using var db = await TestDb.CreateAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var service = new UserProvisioningService(db.Context, clock);
        var ct = TestContext.Current.CancellationToken;
        const string Issuer = "https://login.microsoftonline.com/tid/v2.0";

        // Created when the store still keyed Entra users by 'sub' (pairwise per application).
        var before = await service.UpsertAsync(Principal() with { Issuer = Issuer, Subject = "sub-for-the-website" }, ct);

        // Same user, now keyed by 'oid': the existing account is found by its former 'sub' and moved.
        var website = await service.UpsertAsync(Principal() with { Issuer = Issuer, Subject = "oid-1", LegacySubject = "sub-for-the-website" }, ct);
        website.Id.Should().Be(before.Id);
        (await db.Context.Users.AsNoTracking().SingleAsync(ct)).Subject.Should().Be("oid-1");

        // Another application's token (another 'sub') reaches the same account.
        var clientApp = await service.UpsertAsync(Principal() with { Issuer = Issuer, Subject = "oid-1", LegacySubject = "sub-for-a-client-app" }, ct);
        clientApp.Id.Should().Be(before.Id);
        (await db.Context.Users.AsNoTracking().CountAsync(ct)).Should().Be(1);

        // A new Entra user is created with the 'oid'.
        var newcomer = await service.UpsertAsync(Principal("bob", "bob@example.com") with { Issuer = Issuer, Subject = "oid-2", LegacySubject = "sub-2" }, ct);
        newcomer.Subject.Should().Be("oid-2");
    }

    [Fact]
    public async Task An_account_created_from_entra_v1_tokens_is_kept_when_v2_tokens_arrive()
    {
        await using var db = await TestDb.CreateAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var service = new UserProvisioningService(db.Context, clock);
        var ct = TestContext.Current.CancellationToken;
        const string V1 = "https://sts.windows.net/tid/";
        const string V2 = "https://login.microsoftonline.com/tid/v2.0";

        // Created from a v1 token, keyed by its issuer and per-application 'sub'.
        var before = await service.UpsertAsync(Principal() with { Issuer = V1, Subject = "v1-sub" }, ct);

        // Now normalized: provider issuer + oid; the v1 token's issuer and sub are the former key.
        var after = await service.UpsertAsync(Principal() with { Issuer = V2, Subject = "oid-1", LegacyIssuer = V1, LegacySubject = "v1-sub" }, ct);
        after.Id.Should().Be(before.Id);
        var stored = await db.Context.Users.AsNoTracking().SingleAsync(ct);
        (stored.Issuer, stored.Subject).Should().Be((V2, "oid-1"));

        // A v2 token of the same user (another sub, no legacy issuer) reaches the same account.
        (await service.UpsertAsync(Principal() with { Issuer = V2, Subject = "oid-1", LegacySubject = "v2-sub" }, ct)).Id.Should().Be(before.Id);
        (await db.Context.Users.AsNoTracking().CountAsync(ct)).Should().Be(1);
    }
}
