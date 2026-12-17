#nullable enable
using System.Net;
using System.Text;
using System.Text.Json;
using DespatchWeb.Models.Quotes;
using Microsoft.Extensions.Options;
using Serilog;

namespace DespatchWeb.Services.Quotes;

public sealed class BookingApiOptions
{
    public const string SectionName = "BookingApi";

    public string? BaseUrl { get; set; }
}

public interface IBookingQuoteClient
{
    bool IsConfigured { get; }

    Task<QuoteResult> EmailAsync(int jobId, IReadOnlyList<string> to, string? cookieHeader, CancellationToken ct);
}

/// <summary>
/// The quote email is built and queued by the booking app (accept-link token, email body, the tenant connection the public accept page needs).
/// Dispatch asks it to, as the signed-in user: both apps share the Hub sign-in cookie, so the caller's cookie is forwarded and booking applies its
/// own staff and booking-create-quote checks.
/// </summary>
public sealed class BookingQuoteClient(HttpClient http, IOptions<BookingApiOptions> options, IHostEnvironment environment) : IBookingQuoteClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => Uri.TryCreate(options.Value.BaseUrl, UriKind.Absolute, out var uri)
                                && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && environment.IsDevelopment()));

    public async Task<QuoteResult> EmailAsync(int jobId, IReadOnlyList<string> to, string? cookieHeader, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            Log.Warning("Quote emails from Dispatch are not configured: set BookingApi:BaseUrl to the booking app's https address");
            return Fail("Sending quotes from Dispatch isn't set up on this tenant yet.");
        }

        if (string.IsNullOrWhiteSpace(cookieHeader))
        {
            return Fail("Your sign-in could not be passed to the booking app. Sign in again.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{options.Value.BaseUrl!.TrimEnd('/')}/API/Quote/{jobId}/Email")
            {
                Content = new StringContent(JsonSerializer.Serialize(new {messageId = Guid.NewGuid(), to}, Json), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("Cookie", cookieHeader);

            using var response = await http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            var parsed = Parse(body);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Redirect or HttpStatusCode.Found)
            {
                return Fail("The booking app didn't accept your sign-in. Sign in again.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return Fail(parsed.Message ?? "You don't have permission to send quotes.");
            }

            return response.IsSuccessStatusCode && parsed.Success
                ? new QuoteResult {Success = true, JobId = jobId, State = QuoteRules.Open, ExpiresUtc = parsed.ExpiresUtc}
                : Fail(parsed.Message ?? "The quote could not be sent.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Log.Warning(ex, "Booking app could not be reached to email quote {JobId}", jobId);
            return Fail("The booking app could not be reached. Try again.");
        }
    }

    internal static (bool Success, string? Message, DateTime? ExpiresUtc) Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return (false, null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var success = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
            string? message = null;
            if (root.TryGetProperty("messages", out var messages) && messages.ValueKind == JsonValueKind.Array)
            {
                message = messages.EnumerateArray()
                    .Select(m => m.TryGetProperty("message", out var text) ? text.GetString() : null)
                    .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
            }

            DateTime? expires = root.TryGetProperty("expiresUtc", out var e) && e.ValueKind == JsonValueKind.String && e.TryGetDateTime(out var at) ? at : null;
            return (success, message, expires);
        }
        catch (JsonException)
        {
            return (false, null, null);
        }
    }

    private static QuoteResult Fail(string message) => new() {Success = false, Message = message};
}
