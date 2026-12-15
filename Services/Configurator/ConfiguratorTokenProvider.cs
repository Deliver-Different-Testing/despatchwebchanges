#nullable enable
using System.Text.Json.Serialization;
using DespatchWeb.Models.Configurator;
using Microsoft.Extensions.Options;
using Serilog;

namespace DespatchWeb.Services.Configurator;

public interface IConfiguratorTokenProvider
{
    bool IsConfigured { get; }

    Task<string?> GetTokenAsync(CancellationToken ct);

    void Invalidate();
}

/// <summary>
/// Exchanges the pod's projected service-account token for a configurator service token (RFC 8693). In Development,
/// where there is no cluster, a client secret stands in. Failures return null; callers report "unavailable".
/// </summary>
public sealed class ConfiguratorTokenProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<ConfiguratorApiOptions> options,
    IHostEnvironment environment,
    TimeProvider timeProvider) : IConfiguratorTokenProvider
{
    public const string HttpClientName = nameof(ConfiguratorTokenProvider);
    public const string TokenPath = "/api/v1/service/token";

    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan HalfLifeThreshold = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(15);

    private CachedToken? _cached;
    private DateTimeOffset _retryAfter = DateTimeOffset.MinValue;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.BaseUrl) && (DevSecretUsable || File.Exists(options.Value.AssertionPath));

    private bool DevSecretUsable => environment.IsDevelopment() && !string.IsNullOrWhiteSpace(options.Value.ClientSecret);

    public async Task<string?> GetTokenAsync(CancellationToken ct)
    {
        if (Fresh() is { } token)
        {
            return token;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (Fresh() is { } again)
            {
                return again;
            }

            if (timeProvider.GetUtcNow() < _retryAfter)
            {
                return null;
            }

            _cached = await RequestAsync(ct);
            if (_cached is null)
            {
                _retryAfter = timeProvider.GetUtcNow() + FailureBackoff;
            }

            return _cached?.Value;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Invalidate() => _cached = null;

    private string? Fresh() => _cached is { } c && timeProvider.GetUtcNow() < c.RefreshAt ? c.Value : null;

    private async Task<CachedToken?> RequestAsync(CancellationToken ct)
    {
        try
        {
            if (!IsConfigured)
            {
                return null;
            }

            using var request = BuildRequest();
            if (request is null)
            {
                return null;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(RequestTimeout);

            var client = httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                Log.Warning("Configurator token endpoint returned {Status}", (int)response.StatusCode);
                return null;
            }

            var body = await response.Content.ReadFromJsonAsync<TokenResponse>(timeout.Token);
            if (body is null || string.IsNullOrWhiteSpace(body.AccessToken) || body.ExpiresIn <= 0
                || !string.Equals(body.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
            {
                Log.Warning("Configurator token response was not a usable bearer token");
                return null;
            }

            var lifetime = TimeSpan.FromSeconds(body.ExpiresIn);
            var refreshIn = lifetime > HalfLifeThreshold ? lifetime - RefreshMargin : lifetime / 2;
            return new CachedToken(body.AccessToken, timeProvider.GetUtcNow() + refreshIn);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warning("Configurator token request failed ({Type})", ex.GetType().Name);
            return null;
        }
    }

    private HttpRequestMessage? BuildRequest()
    {
        var settings = options.Value;
        var fields = new List<KeyValuePair<string, string>>();

        if (DevSecretUsable)
        {
            fields.Add(new("grant_type", "client_credentials"));
            fields.Add(new("client_id", settings.ClientId));
            fields.Add(new("client_secret", settings.ClientSecret!));
        }
        else
        {
            // Re-read on every exchange: the kubelet rotates the projected token.
            string assertion;
            try
            {
                assertion = File.ReadAllText(settings.AssertionPath).Trim();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning("Configurator service account token could not be read ({Type})", ex.GetType().Name);
                return null;
            }

            if (assertion.Length == 0)
            {
                return null;
            }

            fields.Add(new("grant_type", "urn:ietf:params:oauth:grant-type:token-exchange"));
            fields.Add(new("subject_token", assertion));
            fields.Add(new("subject_token_type", "urn:ietf:params:oauth:token-type:jwt"));
            fields.Add(new("audience", "configurator"));
        }

        return new HttpRequestMessage(HttpMethod.Post, settings.BaseUrl!.TrimEnd('/') + TokenPath)
        {
            Content = new FormUrlEncodedContent(fields)
        };
    }

    private sealed record CachedToken(string Value, DateTimeOffset RefreshAt);

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("token_type")]
        public string? TokenType { get; set; }

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }
    }
}
