#nullable enable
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
/// The pod's own projected service-account token (audience "configurator"), sent to the configurator as the bearer. The
/// configurator checks it against the cluster's keys, so there is no second token and no shared secret. In Development,
/// where there is no cluster, a client secret stands in. Nothing is returned when the token is missing; callers report
/// "unavailable".
/// </summary>
public sealed class ConfiguratorTokenProvider(
    IOptions<ConfiguratorApiOptions> options,
    IHostEnvironment environment) : IConfiguratorTokenProvider
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(options.Value.BaseUrl) && (DevSecretUsable || File.Exists(options.Value.AssertionPath));

    private bool DevSecretUsable => environment.IsDevelopment() && !string.IsNullOrWhiteSpace(options.Value.ClientSecret);

    public async Task<string?> GetTokenAsync(CancellationToken ct)
    {
        if (!IsConfigured)
        {
            return null;
        }

        if (DevSecretUsable)
        {
            return options.Value.ClientSecret;
        }

        // Read on every call: the kubelet rotates the file well inside its lifetime, and a small local read is cheap.
        try
        {
            var token = (await File.ReadAllTextAsync(options.Value.AssertionPath, ct)).Trim();
            return token.Length == 0 ? null : token;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Configurator service account token could not be read ({Type})", ex.GetType().Name);
            return null;
        }
    }

    // Nothing is cached, so the next read already has whatever the kubelet last wrote.
    public void Invalidate()
    {
    }
}
