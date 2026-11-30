using McpStore.Application.Abstractions;
using McpStore.Application.Auth;

namespace McpStore.Api.Authentication;

/// <summary><see cref="ICurrentUser"/> backed by the current HTTP request's principal.</summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private System.Security.Claims.ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => UserId is not null;

    public Guid? UserId =>
        Guid.TryParse(Principal?.FindFirst(StoreClaims.UserId)?.Value, out var id) ? id : null;

    public bool IsAdmin => string.Equals(Principal?.FindFirst(StoreClaims.IsAdmin)?.Value, "true", StringComparison.Ordinal);

    public IReadOnlyList<string> Roles => Principal?.FindAll(StoreClaims.Role).Select(c => c.Value).ToList() ?? [];

    public IReadOnlyList<string> Scopes => Principal?.FindAll(StoreClaims.Scope).Select(c => c.Value).ToList() ?? [];

    public string TokenKind => Principal?.FindFirst(StoreClaims.TokenKind)?.Value ?? TokenKinds.Jwt;
}
