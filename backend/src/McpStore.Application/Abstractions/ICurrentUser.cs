namespace McpStore.Application.Abstractions;

/// <summary>The caller of the current request, resolved by the API's authentication pipeline.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Store user id (provisioned on first sign-in).</summary>
    Guid? UserId { get; }

    bool IsAdmin { get; }

    IReadOnlyList<string> Roles { get; }

    IReadOnlyList<string> Scopes { get; }

    /// <summary><c>jwt</c>, <c>opaque</c> or <c>pat</c>.</summary>
    string TokenKind { get; }

    /// <summary>Returns the user id or throws <see cref="Exceptions.UnauthorizedException"/>.</summary>
    Guid RequireUserId() => UserId ?? throw new Exceptions.UnauthorizedException("Authentication required");
}
