using McpStore.Application.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Authentication;

/// <summary>
/// Writes RFC 6750 / RFC 9728 compliant 401 and 403 responses:
/// <c>WWW-Authenticate: Bearer resource_metadata="…/.well-known/oauth-protected-resource[/path]"</c>, as required by the
/// MCP authorization specification, plus a problem-details body.
/// </summary>
public static partial class AuthChallenge
{
    public static string ResourceMetadataUrl(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var store = context.RequestServices.GetRequiredService<IOptions<StoreOptions>>().Value;
        var path = context.Request.Path.Value ?? string.Empty;
        var isMcpResource = path.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/gateway/", StringComparison.OrdinalIgnoreCase);
        return isMcpResource
            ? $"{store.PublicBase}/.well-known/oauth-protected-resource{path.TrimEnd('/')}"
            : $"{store.PublicBase}/.well-known/oauth-protected-resource";
    }

    public static string Header(HttpContext context, string? error = null, string? description = null)
    {
        var parts = new List<string> { $"resource_metadata=\"{ResourceMetadataUrl(context)}\"" };
        if (!string.IsNullOrEmpty(error))
        {
            parts.Add($"error=\"{error}\"");
        }

        if (!string.IsNullOrEmpty(description))
        {
            parts.Add($"error_description=\"{HeaderSafe(description)}\"");
        }

        return "Bearer " + string.Join(", ", parts);
    }

    /// <summary>Header values must be printable ASCII: drop quotes, control characters and anything non-ASCII.</summary>
    private static string HeaderSafe(string value) =>
        new(value.Select(c => c is >= ' ' and <= '~' && c != '"' && c != '\\' ? c : c is '\r' or '\n' or '\t' ? ' ' : '?').ToArray());

    public static Task WriteUnauthorizedAsync(HttpContext context, string? failure)
    {
        ArgumentNullException.ThrowIfNull(context);
        var hasToken = context.Request.Headers.Authorization.Count > 0;
        var error = hasToken ? "invalid_token" : null;
        var description = hasToken ? failure ?? "The access token is invalid" : "Authentication required";
        return WriteAsync(context, StatusCodes.Status401Unauthorized, error, description);
    }

    public static Task WriteForbiddenAsync(HttpContext context, string description = "Administrator role required") =>
        WriteAsync(context, StatusCodes.Status403Forbidden, "insufficient_scope", description);

    private static async Task WriteAsync(HttpContext context, int status, string? error, string description)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = status;
        context.Response.Headers.WWWAuthenticate = Header(context, error, description);
        WarnOnPublicUrlMismatch(context);
        var problem = new ProblemDetails
        {
            Status = status,
            Title = status == 401 ? "Unauthorized" : "Forbidden",
            Detail = description,
            Instance = context.Request.Path,
        };
        if (error is not null)
        {
            problem.Extensions["error"] = error;
        }

        await context.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json");
    }

    /// <summary>
    /// Discovery URLs come from <c>Store:PublicUrl</c>. When a client reaches the store at another address (reverse
    /// proxy, DNS name, localhost), it cannot follow them: VS Code reports "MCP server requires authentication" and never
    /// opens the browser. Say so in the log, where an administrator looks.
    /// </summary>
    private static void WarnOnPublicUrlMismatch(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (!path.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("/gateway/", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var store = context.RequestServices.GetRequiredService<IOptions<StoreOptions>>().Value;
        var reached = $"{context.Request.Scheme}://{context.Request.Host.Value}";
        if (Uri.TryCreate(store.PublicBase, UriKind.Absolute, out var configured)
            && !string.Equals(configured.GetLeftPart(UriPartial.Authority), reached, StringComparison.OrdinalIgnoreCase))
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AuthChallenge));
            LogPublicUrlMismatch(logger, reached, configured.GetLeftPart(UriPartial.Authority));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "An MCP client reached the store at {Reached}, but Store:PublicUrl is {Configured}: OAuth discovery points the client there, so it cannot sign in. Set Store:PublicUrl to the address clients use (behind a reverse proxy, forward X-Forwarded-Proto/Host).")]
    private static partial void LogPublicUrlMismatch(ILogger logger, string reached, string configured);
}
