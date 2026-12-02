namespace McpStore.Application.Exceptions;

/// <summary>Base class for errors that map to an HTTP problem response.</summary>
public abstract class AppException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class NotFoundException(string message) : AppException(message, 404);

public sealed class ForbiddenException(string message) : AppException(message, 403);

public sealed class UnauthorizedException(string message) : AppException(message, 401);

public sealed class ConflictException(string message) : AppException(message, 409);

/// <summary>
/// The user has not connected their account to a server that acts as each user by authorization (HTTP 409). The gateway
/// turns it into a 401 challenge for store OAuth clients, so they sign in again and the authorization is chained.
/// </summary>
public sealed class AccountNotConnectedException(string message) : AppException(message, 409);

/// <summary>Business validation failure (HTTP 422) with optional per-field errors.</summary>
public sealed class ValidationException(string message, IReadOnlyDictionary<string, string[]>? errors = null)
    : AppException(message, 422)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors ?? new Dictionary<string, string[]>();
}

/// <summary>Upstream failure (e.g. gateway cannot start the server) — HTTP 502.</summary>
public sealed class UpstreamException(string message, bool rejected = false) : AppException(message, 502)
{
    /// <summary>The authorization server refused the request (4xx OAuth error), as opposed to being unreachable or failing.</summary>
    public bool Rejected { get; } = rejected;
}
