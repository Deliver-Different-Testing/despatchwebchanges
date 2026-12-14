using DespatchWeb.Extensions;

namespace DespatchWeb.Middleware;

/// <summary>
/// Verifies X-Requested-With header on state-changing requests (POST, PUT, PATCH, DELETE).
/// Combined with SameSite cookies, this prevents CSRF attacks.
/// </summary>
public class CsrfProtectionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Method;
        var isStateChangingRequest = method is "POST" or "PUT" or "PATCH" or "DELETE";

        // Integration Manager's bearer-only endpoints: their scheme never reads a cookie, so there is no ambient
        // credential for a forged request to ride on.
        var isImServiceCall = VoiceAgentAssignAuthentication.ImServicePathPrefixes.Any(prefix =>
                                  context.Request.Path.StartsWithSegments(prefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                              && context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

        if (isStateChangingRequest && !isImServiceCall && !context.Request.Path.StartsWithSegments("/healthz")
            && !context.Request.Path.Equals(CspReportEndpoint.Path, StringComparison.OrdinalIgnoreCase))
        {
            var hasXhrHeader = context.Request.Headers.XRequestedWith == "XMLHttpRequest";
            if (!hasXhrHeader)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsync("Invalid request - missing required header");
                return;
            }
        }

        await next(context);
    }
}
