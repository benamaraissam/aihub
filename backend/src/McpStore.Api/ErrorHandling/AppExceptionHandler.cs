using McpStore.Application.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.ErrorHandling;

/// <summary>Maps application exceptions to RFC 7807 problem details (<c>detail</c> carries the reason).</summary>
public sealed partial class AppExceptionHandler(IProblemDetailsService problemDetails, ILogger<AppExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        int status;
        ProblemDetails problem;
        switch (exception)
        {
            case ValidationException v:
                status = v.StatusCode;
                problem = new ValidationProblemDetails(v.Errors.ToDictionary(kv => kv.Key, kv => kv.Value)) { Detail = v.Message };
                break;
            case AppException app:
                status = app.StatusCode;
                problem = new ProblemDetails { Detail = app.Message };
                if (status == StatusCodes.Status401Unauthorized)
                {
                    httpContext.Response.Headers.WWWAuthenticate = Authentication.AuthChallenge.Header(httpContext, "invalid_token", app.Message);
                }

                break;
            case BadHttpRequestException bad:
                status = bad.StatusCode;
                problem = new ProblemDetails { Detail = bad.Message };
                break;
            case OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested:
                return true;
            default:
                LogUnhandled(logger, exception);
                return false;
        }

        problem.Status = status;
        problem.Title ??= ReasonPhrase(status);
        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static string ReasonPhrase(int status) => Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(status);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception")]
    private static partial void LogUnhandled(ILogger logger, Exception exception);
}
