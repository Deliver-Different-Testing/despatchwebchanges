#nullable enable
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Serilog;

namespace DespatchWeb.Services.IntegrationManager;

public sealed class IntegrationManagerOptions
{
    public const string SectionName = "IntegrationManager";

    /// <summary>Optional override that pins Integration Manager's URL for this deployment; when set the request Host is never used.</summary>
    public string? BaseUrl { get; set; }

    /// <summary>With no BaseUrl, the request host must end with one of these before it is turned into an Integration Manager URL.</summary>
    public string[] TrustedHostSuffixes { get; set; } = [".deliverdifferent.com"];

    public string AssertionPath { get; set; } = "/var/run/secrets/dfrnt/im-token";
}

/// <summary>The signed-in user the exchange token is for. Integration Manager trusts these because this app checked them.</summary>
public sealed record ExchangeContext(int TenantId, string? UserId, int? ClientId, string? TimeZone, string? UserName);

public interface IIntegrationManagerTokenProvider
{
    bool IsConfigured { get; }

    /// <summary>A token Integration Manager accepts for this tenant and user, or null when it can't be had.</summary>
    Task<string?> GetTokenAsync(string baseUrl, ExchangeContext context, CancellationToken ct);
}

/// <summary>Exchanges this pod's Kubernetes identity token (audience "integrationmanager") for a short-lived Integration Manager token (RFC 8693).</summary>
public sealed class IntegrationManagerTokenProvider(
    HttpClient httpClient,
    IOptions<IntegrationManagerOptions> options,
    TimeProvider timeProvider) : IIntegrationManagerTokenProvider
{
    private const int PruneAbove = 2000;
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan HalfLifeThreshold = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<(string, ExchangeContext), CachedToken> _cache = new();

    public bool IsConfigured => File.Exists(options.Value.AssertionPath);

    public async Task<string?> GetTokenAsync(string baseUrl, ExchangeContext context, CancellationToken ct)
    {
        if (context.TenantId <= 0 || !IsConfigured)
        {
            return null;
        }

        var key = (baseUrl, context);
        if (_cache.TryGetValue(key, out var entry) && timeProvider.GetUtcNow() < entry.RefreshAt)
        {
            return entry.Value;
        }

        var fetched = await RequestAsync(baseUrl, context, ct);
        if (fetched is null)
        {
            return null;
        }

        if (_cache.Count > PruneAbove)
        {
            var now = timeProvider.GetUtcNow();
            foreach (var stale in _cache.Where(e => e.Value.RefreshAt <= now).Select(e => e.Key))
            {
                _cache.TryRemove(stale, out _);
            }
        }

        _cache[key] = fetched;
        return fetched.Value;
    }

    private async Task<CachedToken?> RequestAsync(string baseUrl, ExchangeContext context, CancellationToken ct)
    {
        try
        {
            var assertion = (await File.ReadAllTextAsync(options.Value.AssertionPath, ct)).Trim();
            if (assertion.Length == 0)
            {
                Log.Warning("Integration Manager token exchange skipped: the service account token file is empty");
                return null;
            }

            var form = new List<KeyValuePair<string, string>>
            {
                new("grant_type", "urn:ietf:params:oauth:grant-type:token-exchange"),
                new("subject_token", assertion),
                new("subject_token_type", "urn:ietf:params:oauth:token-type:jwt"),
                new("audience", "integrationmanager"),
                new("tenant_id", context.TenantId.ToString(CultureInfo.InvariantCulture))
            };
            if (context.ClientId is { } clientId) form.Add(new("client_id", clientId.ToString(CultureInfo.InvariantCulture)));
            if (!string.IsNullOrEmpty(context.TimeZone)) form.Add(new("time_zone", context.TimeZone));
            if (!string.IsNullOrEmpty(context.UserName)) form.Add(new("user_name", context.UserName));
            if (!string.IsNullOrEmpty(context.UserId)) form.Add(new("user_id", context.UserId));

            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/v1/auth/service-token")
            {
                Content = new FormUrlEncodedContent(form)
            };

            request.Headers.Add("X-Requested-With", "XMLHttpRequest");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            using var response = await httpClient.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                Log.Warning("Integration Manager token exchange was refused with {Status}", (int)response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<TokenResponse>(timeout.Token);
            if (body is null || string.IsNullOrWhiteSpace(body.AccessToken) || body.ExpiresIn <= 0)
            {
                Log.Warning("Integration Manager token response was missing access_token or expires_in");
                return null;
            }

            var lifetime = TimeSpan.FromSeconds(body.ExpiresIn);
            var refreshIn = lifetime > HalfLifeThreshold ? lifetime - RefreshMargin : lifetime / 2;
            return new CachedToken(body.AccessToken, timeProvider.GetUtcNow() + refreshIn);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warning("Integration Manager token exchange failed ({Type})", ex.GetType().Name);
            return null;
        }
    }

    private sealed record CachedToken(string Value, DateTimeOffset RefreshAt);

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}
