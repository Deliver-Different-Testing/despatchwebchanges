using System.Text.Json;
using System.Threading.RateLimiting;
using Serilog;

namespace DespatchWeb.Middleware;

public sealed record CspViolationSummary(
    string Directive,
    string BlockedOrigin,
    string DocumentPath,
    string SourceOrigin,
    string Disposition)
{
    public static IReadOnlyList<CspViolationSummary> Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var results = new List<CspViolationSummary>();
            switch (doc.RootElement.ValueKind)
            {
                case JsonValueKind.Object when doc.RootElement.TryGetProperty("csp-report", out var legacy)
                                               && legacy.ValueKind == JsonValueKind.Object:
                    results.Add(From(legacy));
                    break;
                case JsonValueKind.Array:
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object
                            && Text(item, "type") == "csp-violation"
                            && item.TryGetProperty("body", out var body)
                            && body.ValueKind == JsonValueKind.Object)
                        {
                            results.Add(From(body));
                        }
                    }

                    break;
            }

            return results;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static CspViolationSummary From(JsonElement e) => new(
        Truncate(Text(e, "violated-directive") ?? Text(e, "effectiveDirective") ?? Text(e, "violatedDirective")),
        Origin(Text(e, "blocked-uri") ?? Text(e, "blockedURL")),
        Path(Text(e, "document-uri") ?? Text(e, "documentURL")),
        Origin(Text(e, "source-file") ?? Text(e, "sourceFile")),
        Truncate(Text(e, "disposition")));

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Origin(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? Truncate(HostOrigin(uri))
            : value is "inline" or "eval" or "data" or "blob" or "wasm-eval" or "trusted-types-policy" ? value : "other";
    }

    private static string HostOrigin(Uri uri) =>
        uri.IsDefaultPort ? $"{uri.Scheme}://{uri.Host}" : $"{uri.Scheme}://{uri.Host}:{uri.Port}";

    private static bool IsLineBreaking(char c) =>
        char.IsControl(c)
        || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator;

    private static string Path(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? Truncate(uri.AbsolutePath) : string.Empty;

    private static string Truncate(string? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        var clipped = value.Length <= 80 ? value : value[..80];
        return string.Create(clipped.Length, clipped, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = IsLineBreaking(source[i]) ?' ' : source[i];
            }
        });
    }
}

public static class CspReportEndpoint
{
    public const string Path = "/api/csp-report";
    private const int MaxBodyBytes = 8 * 1024;
    private const int MaxLoggedPerRequest = 5;
    public const int DefaultPermitsPerMinute = 30;

    public static void MapCspReportEndpoint(this IEndpointRouteBuilder endpoints, int permitsPerMinute = DefaultPermitsPerMinute)
    {
        var limiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));

        endpoints.MapPost(Path, async (HttpContext context) =>
        {
            using var lease = limiter.AttemptAcquire(context);
            if (!lease.IsAcquired)
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            if (context.Request.ContentLength > MaxBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            using var reader = new StreamReader(context.Request.Body);
            var buffer = new char[MaxBodyBytes + 1];
            var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
            if (read > MaxBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            foreach (var violation in CspViolationSummary.Parse(new string(buffer, 0, read)).Take(MaxLoggedPerRequest))
            {
                Log.Warning("CSP violation {Directive} blocked {BlockedOrigin} on {DocumentPath} from {SourceOrigin} ({Disposition})",
                    violation.Directive, violation.BlockedOrigin, violation.DocumentPath, violation.SourceOrigin,
                    violation.Disposition);
            }

            return Results.NoContent();
        }).AllowAnonymous();
    }
}
