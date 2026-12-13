using System.Text.Json;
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
            ? uri.GetLeftPart(UriPartial.Authority)
            : value is "inline" or "eval" or "data" or "blob" or "wasm-eval" or "trusted-types-policy" ? value : "other";
    }

    private static string Path(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) ? Truncate(uri.AbsolutePath) : string.Empty;

    private static string Truncate(string? value) =>
        value is null ? string.Empty : value.Length <= 80 ? value : value[..80];
}

public static class CspReportEndpoint
{
    public const string Path = "/api/csp-report";
    private const int MaxBodyBytes = 8 * 1024;

    public static void MapCspReportEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost(Path, async (HttpContext context) =>
        {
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

            foreach (var violation in CspViolationSummary.Parse(new string(buffer, 0, read)))
            {
                Log.Warning("CSP violation {Directive} blocked {BlockedOrigin} on {DocumentPath} from {SourceOrigin} ({Disposition})",
                    violation.Directive, violation.BlockedOrigin, violation.DocumentPath, violation.SourceOrigin,
                    violation.Disposition);
            }

            return Results.NoContent();
        }).AllowAnonymous();
}
