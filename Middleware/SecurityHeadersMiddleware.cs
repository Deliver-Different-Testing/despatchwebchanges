using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace DespatchWeb.Middleware;

public static class CspNonce
{
    public const string ItemKey = "CspNonce";
    public const string Placeholder = "__CSP_NONCE__";

    public static string Create() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
}

public sealed class CspOptions
{
    public const string Section = "Security:Csp";

    /// <summary>Enforces the nonce policy (no script unsafe-inline/unsafe-eval) instead of reporting it.</summary>
    public bool EnforceNonce { get; set; }
}

/// <summary>
/// Adds security headers (X-Content-Type-Options, X-Frame-Options, CSP, HSTS, etc.)
/// to all responses.
/// </summary>
public class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment, IOptions<CspOptions> cspOptions)
{
    private const string ReportEndpointName = "csp-endpoint";

    private const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline' 'unsafe-eval' https://js.api.here.com https://ajax.googleapis.com https://cdnjs.cloudflare.com; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com https://ajax.googleapis.com https://js.api.here.com https://api.fontshare.com; " +
        "img-src 'self' data: blob: https:; " +
        "font-src 'self' https://fonts.gstatic.com https://cdn.fontshare.com data:; " +
        "connect-src 'self' blob: https://*.here.com https://*.hereapi.com https://*.googleapis.com; " +
        "worker-src 'self' blob:; " +
        "frame-ancestors 'none'; " +
        "frame-src 'none'; " +
        "object-src 'none'; " +
        "manifest-src 'self'; " +
        "base-uri 'self'; " +
        "form-action 'self';";

    private const string ContentSecurityPolicyProduction =
        ContentSecurityPolicy + " upgrade-insecure-requests;";

    private static string NoncePolicy(string nonce, bool upgradeInsecure) =>
        "default-src 'self'; " +
        $"script-src 'nonce-{nonce}' 'strict-dynamic' https://js.api.here.com https://ajax.googleapis.com https://cdnjs.cloudflare.com; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com https://ajax.googleapis.com https://js.api.here.com https://api.fontshare.com; " +
        "img-src 'self' data: blob: https://img.icons8.com https://*.here.com https://*.hereapi.com; " +
        "font-src 'self' https://fonts.gstatic.com https://cdn.fontshare.com data:; " +
        "connect-src 'self' blob: https://*.here.com https://*.hereapi.com https://*.googleapis.com; " +
        "worker-src 'self' blob:; " +
        "frame-ancestors 'none'; " +
        "frame-src 'none'; " +
        "object-src 'none'; " +
        "manifest-src 'self'; " +
        "base-uri 'none'; " +
        "form-action 'self'; " +
        $"report-uri {CspReportEndpoint.Path}; " +
        $"report-to {ReportEndpointName};" +
        (upgradeInsecure ? " upgrade-insecure-requests;" : string.Empty);

    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        var isDevelopment = environment.IsDevelopment();

        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "geolocation=(), microphone=()";

        if (!isDevelopment)
        {
            headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
        }

        var nonce = CspNonce.Create();
        context.Items[CspNonce.ItemKey] = nonce;
        var noncePolicy = NoncePolicy(nonce, !isDevelopment);
        headers["Reporting-Endpoints"] = $"{ReportEndpointName}=\"{CspReportEndpoint.Path}\"";

        if (cspOptions.Value.EnforceNonce)
        {
            headers.ContentSecurityPolicy = noncePolicy;
        }
        else
        {
            headers.ContentSecurityPolicy = isDevelopment ? ContentSecurityPolicy : ContentSecurityPolicyProduction;
            headers["Content-Security-Policy-Report-Only"] = noncePolicy;
        }

        await next(context);
    }
}
