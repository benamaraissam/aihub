namespace McpStore.Application.OAuth;

/// <summary>OAuth 2.1 / RFC 7591 error codes used by the authorization server.</summary>
public static class OAuthErrors
{
    public const string InvalidRequest = "invalid_request";
    public const string InvalidClient = "invalid_client";
    public const string InvalidGrant = "invalid_grant";
    public const string UnauthorizedClient = "unauthorized_client";
    public const string UnsupportedGrantType = "unsupported_grant_type";
    public const string UnsupportedResponseType = "unsupported_response_type";
    public const string InvalidScope = "invalid_scope";
    public const string InvalidTarget = "invalid_target";
    public const string AccessDenied = "access_denied";
    public const string ServerError = "server_error";
    public const string TemporarilyUnavailable = "temporarily_unavailable";
    public const string InvalidRedirectUri = "invalid_redirect_uri";
    public const string InvalidClientMetadata = "invalid_client_metadata";
}

/// <summary>
/// A protocol error, rendered as <c>{"error", "error_description"}</c> by the token / registration endpoints, sent back
/// to the client's redirect URI by the authorization endpoint once that URI is trusted (<see cref="RedirectUri"/>), or
/// shown as an error page otherwise. Not an <see cref="Exceptions.AppException"/>: OAuth clients expect the RFC
/// format, not problem details.
/// </summary>
public sealed class OAuthException : Exception
{
    public OAuthException(string error, string description, int statusCode = 400)
        : base(description)
    {
        Error = error;
        StatusCode = statusCode;
    }

    public OAuthException(string error, string description, string redirectUri, string? state)
        : this(error, description)
    {
        RedirectUri = redirectUri;
        State = state;
    }

    public string Error { get; }

    public int StatusCode { get; }

    /// <summary>Validated redirect URI of the client to send the error to; <c>null</c> = show an error page.</summary>
    public string? RedirectUri { get; }

    public string? State { get; }

    public static OAuthException InvalidRequest(string description) => new(OAuthErrors.InvalidRequest, description);

    public static OAuthException InvalidGrant(string description) => new(OAuthErrors.InvalidGrant, description);

    public static OAuthException InvalidClient(string description) => new(OAuthErrors.InvalidClient, description, 401);
}
