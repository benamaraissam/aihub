using McpStore.Application.Exceptions;
using McpStore.Application.OAuth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace McpStore.Api.OAuth;

/// <summary>Renders <see cref="OAuthException"/> as the RFC 6749 §5.2 JSON error (token, registration, revocation).</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class OAuthJsonErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not OAuthException ex)
        {
            return;
        }

        if (ex.StatusCode == StatusCodes.Status401Unauthorized && context.HttpContext.Request.Headers.Authorization.Count > 0)
        {
            context.HttpContext.Response.Headers.WWWAuthenticate = "Basic realm=\"oauth\"";
        }

        context.HttpContext.Response.Headers.CacheControl = "no-store";
        context.Result = new JsonResult(new { error = ex.Error, error_description = ex.Message }) { StatusCode = ex.StatusCode };
        context.ExceptionHandled = true;
    }
}

/// <summary>
/// Authorization endpoint errors: back to the client's redirect URI once it has been validated, otherwise an error
/// page for the user (never redirect to an unverified URI: RFC 6749 §4.1.2.1).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class OAuthBrowserErrorsAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        var ex = context.Exception switch
        {
            OAuthException oauth => oauth,

            // e.g. a provider's discovery document is unreachable: still a page for the user, not problem JSON.
            AppException app => new OAuthException(OAuthErrors.TemporarilyUnavailable, app.Message, app.StatusCode),
            _ => null,
        };
        if (ex is null)
        {
            return;
        }

        if (ex.RedirectUri is { } redirect)
        {
            context.Result = new RedirectResult(redirect);
        }
        else
        {
            context.HttpContext.Response.Headers.ContentSecurityPolicy = OAuthPages.ContentSecurityPolicy;
            context.Result = new ContentResult
            {
                // A page for a person: 401 would call for an HTTP authentication challenge.
                StatusCode = ex.StatusCode == StatusCodes.Status401Unauthorized ? StatusCodes.Status400BadRequest : ex.StatusCode,
                ContentType = "text/html; charset=utf-8",
                Content = OAuthPages.Error(Title(ex.Error), ex.Message),
            };
        }

        context.ExceptionHandled = true;
    }

    private static string Title(string error) => error switch
    {
        OAuthErrors.AccessDenied or OAuthErrors.UnauthorizedClient => "Sign-in not allowed",
        OAuthErrors.InvalidClient => "Unknown application",
        OAuthErrors.TemporarilyUnavailable => "Sign-in unavailable",
        _ => "Sign-in request invalid",
    };
}
