#nullable enable
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using DespatchWeb.Models.Configurator;
using Microsoft.Extensions.Options;
using Serilog;

namespace DespatchWeb.Services.Configurator;

/// <param name="Status">The configurator's status code, or 503 when it could not be reached.</param>
public sealed record ConfiguratorResult(int Status, string? Body)
{
    public static ConfiguratorResult Unavailable { get; } = new((int)HttpStatusCode.ServiceUnavailable, null);
}

public interface IConfiguratorQuoteRequestClient
{
    bool IsConfigured { get; }

    Task<ConfiguratorResult> SendAsync(HttpMethod method, string relativePath, string? jsonBody, int actingUserId, CancellationToken ct);
}

/// <summary>
/// Agent quote requests live in the configurator. This forwards a Dispatch user's request to its service API with the
/// service token, naming the acting user so the configurator's audit trail still has a person on it.
/// </summary>
public sealed class ConfiguratorQuoteRequestClient(
    HttpClient http,
    IConfiguratorTokenProvider tokens,
    IOptions<ConfiguratorApiOptions> options,
    IHostEnvironment environment) : IConfiguratorQuoteRequestClient
{
    public const string ServicePath = "/api/v1/service/job-quote-requests";
    public const string ActingUserHeader = "X-Acting-User-Id";

    public bool IsConfigured => tokens.IsConfigured;

    public async Task<ConfiguratorResult> SendAsync(
        HttpMethod method, string relativePath, string? jsonBody, int actingUserId, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            Log.Warning("Agent quote requests are not configured: set ConfiguratorApi:BaseUrl and mount the configurator service-account token");
            return ConfiguratorResult.Unavailable;
        }

        if (!Uri.TryCreate(options.Value.BaseUrl, UriKind.Absolute, out var baseUri)
            || !(baseUri.Scheme == Uri.UriSchemeHttps || (baseUri.Scheme == Uri.UriSchemeHttp && environment.IsDevelopment())))
        {
            Log.Warning("ConfiguratorApi:BaseUrl must be an absolute https URL (http is allowed only in Development)");
            return ConfiguratorResult.Unavailable;
        }

        var token = await tokens.GetTokenAsync(ct);
        if (token is null)
        {
            return ConfiguratorResult.Unavailable;
        }

        try
        {
            using var request = new HttpRequestMessage(method, options.Value.BaseUrl!.TrimEnd('/') + ServicePath + relativePath);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add(ActingUserHeader, actingUserId.ToString());
            if (jsonBody is not null)
            {
                request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            }

            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                Log.Warning("Configurator rejected the service token: {Status} for {Method} {Path}", (int)response.StatusCode, method, relativePath);
            }

            return new ConfiguratorResult((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Log.Warning("Configurator request {Method} {Path} failed ({Type})", method, relativePath, ex.GetType().Name);
            // A write that timed out may still have gone through, so it must not read as a plain failure.
            return method != HttpMethod.Get && ex is TaskCanceledException
                ? new ConfiguratorResult((int)HttpStatusCode.GatewayTimeout, null)
                : ConfiguratorResult.Unavailable;
        }
    }
}
