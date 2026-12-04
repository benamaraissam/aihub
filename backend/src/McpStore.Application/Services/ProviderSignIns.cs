using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace McpStore.Application.Services;

internal sealed partial class ProviderSignIns(
    IStoreDbContext db,
    IUpstreamIdentity upstream,
    ISecretProtector secrets,
    TimeProvider clock,
    ILogger<ProviderSignIns> logger) : IProviderSignIns
{
    /// <summary>Key of the refresh token in <see cref="ProviderSignInEntity.RefreshTokenProtected"/>.</summary>
    internal const string RefreshKey = "refresh_token";

    public async Task KeepAsync(Guid userId, string provider, string? accessToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return;
        }

        string? refreshToken;
        try
        {
            refreshToken = await upstream.WebSignInRefreshTokenAsync(provider, accessToken, cancellationToken);
        }
        catch (Exception ex) when (ex is UpstreamRejectedException or UpstreamException)
        {
            LogNotKept(logger, provider, ex.Message);
            return;
        }

        if (refreshToken is null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var value = secrets.Protect(new Dictionary<string, string> { [RefreshKey] = refreshToken });
        var existing = await db.ProviderSignIns.FirstOrDefaultAsync(s => s.UserId == userId && s.Provider == provider, cancellationToken);
        if (existing is null)
        {
            db.ProviderSignIns.Add(new ProviderSignInEntity { UserId = userId, Provider = provider, RefreshTokenProtected = value, CreatedAt = now, UpdatedAt = now });
        }
        else
        {
            existing.RefreshTokenProtected = value;
            existing.UpdatedAt = now;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public Task ForgetAsync(Guid userId, CancellationToken cancellationToken = default) =>
        db.ProviderSignIns.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Website sign-in at {Provider} kept no renewable sign-in: {Reason}")]
    private static partial void LogNotKept(ILogger logger, string provider, string reason);
}
