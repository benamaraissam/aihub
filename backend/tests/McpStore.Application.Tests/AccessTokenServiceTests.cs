using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Services;
using McpStore.Application.Tests.Support;
using McpStore.Domain.Entities;
using Microsoft.Extensions.Time.Testing;

namespace McpStore.Application.Tests;

public sealed class AccessTokenServiceTests
{
    [Fact]
    public async Task Tokens_are_hashed_validated_and_expire()
    {
        await using var db = await TestDb.CreateAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var user = new UserEntity { Issuer = "iss", Subject = "sub", Username = "bob" };
        db.Context.Users.Add(user);
        await db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var service = new AccessTokenService(db.Context, clock);

        var created = await service.CreateAsync(user.Id, new ApiTokenCreateRequest { Name = "cli", ExpiresInDays = 1 }, TestContext.Current.CancellationToken);
        created.Token.Should().StartWith("mcps_");
        db.Context.ApiTokens.Single().TokenHash.Should().Be(AccessTokenService.Hash(created.Token)).And.NotContain(created.Token);

        (await service.ValidateAsync(created.Token, TestContext.Current.CancellationToken)).Should().NotBeNull();
        (await service.ValidateAsync("mcps_unknown", TestContext.Current.CancellationToken)).Should().BeNull();
        (await service.ValidateAsync("not-a-pat", TestContext.Current.CancellationToken)).Should().BeNull();

        clock.Advance(TimeSpan.FromDays(2));
        (await service.ValidateAsync(created.Token, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Users_cannot_delete_tokens_of_others()
    {
        await using var db = await TestDb.CreateAsync();
        var alice = new UserEntity { Issuer = "iss", Subject = "a", Username = "alice" };
        var bob = new UserEntity { Issuer = "iss", Subject = "b", Username = "bob" };
        db.Context.Users.AddRange(alice, bob);
        await db.Context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var service = new AccessTokenService(db.Context, TimeProvider.System);
        var token = await service.CreateAsync(alice.Id, new ApiTokenCreateRequest { Name = "a" }, TestContext.Current.CancellationToken);

        var act = () => service.DeleteAsync(bob.Id, token.Id, TestContext.Current.CancellationToken);
        await act.Should().ThrowAsync<NotFoundException>();
        (await service.ListAsync(alice.Id, TestContext.Current.CancellationToken)).Should().ContainSingle();
    }
}
