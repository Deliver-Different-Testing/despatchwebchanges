#nullable enable
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using DespatchWeb.Helpers;
using Microsoft.Extensions.Options;
using Serilog;

namespace DespatchWeb.Services.IntegrationManager;

public interface IIntegrationManagerAccess
{
    /// <summary>Integration Manager's URL and a bearer token for the signed-in user; either is null when it can't be had.</summary>
    Task<(string? BaseUrl, string? BearerToken)> ResolveAsync(string caller, CancellationToken ct);
}

/// <summary>
/// Finds Integration Manager and gets a token for the signed-in user by exchanging this pod's identity, so no shared secret or
/// connection string leaves this app. Development has no projected token and keeps minting the local one.
/// </summary>
public sealed class IntegrationManagerAccess(
    IHttpContextAccessor contextAccessor,
    IWebHostEnvironment environment,
    IIntegrationManagerTokenProvider tokens,
    IOptions<IntegrationManagerOptions> options) : IIntegrationManagerAccess
{
    private const string AppHostWord = "despatch";
    private const string ImHostWord = "integrationmanager";

    public async Task<(string? BaseUrl, string? BearerToken)> ResolveAsync(string caller, CancellationToken ct)
    {
        var baseUrl = environment.IsDevelopment()
            ? Environment.GetEnvironmentVariable("IntegrationManagerUrl")?.TrimEnd('/')
            : options.Value.BaseUrl?.Trim().TrimEnd('/') is { Length: > 0 } pinned ? pinned : DeriveBaseUrl();
        if (string.IsNullOrEmpty(baseUrl))
        {
            Log.Error("Unable to determine Integration Manager URL for {Caller}", caller);
            return (null, null);
        }

        var user = contextAccessor.HttpContext?.User;
        var tenant = user?.FindFirst("CurrentTenantID")?.Value;
        if (!int.TryParse(tenant, out var tenantId) || tenantId <= 0)
        {
            Log.Error("Missing tenant on the signed-in user for Integration Manager ({Caller})", caller);
            return (baseUrl, null);
        }

        if (environment.IsDevelopment())
        {
            return (baseUrl, MintLocalToken(user!, tenantId, caller));
        }

        var context = new ExchangeContext(
            tenantId,
            user!.FindFirst("UserID")?.Value,
            int.TryParse(user.FindFirst("ClientID")?.Value, out var clientId) && clientId > 0 ? clientId : null,
            user.FindFirst("TimeZone")?.Value,
            user.FindFirst(ClaimTypes.Name)?.Value);
        var token = await tokens.GetTokenAsync(baseUrl, context, ct);
        if (token is null)
        {
            Log.Error("Unable to get an Integration Manager token for {Caller}", caller);
        }

        return (baseUrl, token);
    }

    // The Host header is client-controlled and this URL receives the pod's identity token, so the host must sit under a trusted domain.
    private string? DeriveBaseUrl()
    {
        var host = contextAccessor.HttpContext?.Request.Host.Host;
        if (string.IsNullOrEmpty(host)
            || !options.Value.TrustedHostSuffixes.Any(s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase) && host.Length > s.Length)
            || !host.Contains(AppHostWord, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return $"https://{host.Replace(AppHostWord, ImHostWord, StringComparison.OrdinalIgnoreCase)}";
    }

    private static string? MintLocalToken(ClaimsPrincipal user, int tenantId, string caller)
    {
        var connectionString = user.FindFirst("Connection")?.Value;
        var timeZone = user.FindFirst("TimeZone")?.Value;
        var userName = user.FindFirst(ClaimTypes.Name)?.Value;
        if (string.IsNullOrEmpty(connectionString) || string.IsNullOrEmpty(timeZone) || string.IsNullOrEmpty(userName))
        {
            Log.Error("Missing required user claims for the local Integration Manager token ({Caller})", caller);
            return null;
        }

        var clientId = user.FindFirst("ClientID")?.Value;
        var token = AuthenticationExtensions.CreateApiToken(userName, tenantId, connectionString, timeZone,
            string.IsNullOrEmpty(clientId) ? null : int.Parse(clientId));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
