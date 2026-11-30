using McpStore.Application.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Authentication;

/// <summary>
/// Writes RFC 6750 / RFC 9728 compliant 401 and 403 responses:
/// <c>WWW-Authenticate: Bearer resource_metadata="…/.well-known/oauth-protected-resource[/path]"</c>, as required by the
/// MCP authorization specification, plus a problem-details body.
/// </summary>
public static class AuthChallenge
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
            parts.Add($"error_description=\"{description.Replace("\"", string.Empty, StringComparison.Ordinal)}\"");
        }

        return "Bearer " + string.Join(", ", parts);
    }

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
}
