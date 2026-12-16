using DespatchWeb.Models.Configurator;
using DespatchWeb.Services.Configurator;
using Microsoft.Extensions.Options;

namespace DespatchWeb.Extensions;

public static class ConfiguratorApiServiceCollectionExtensions
{
    private const string HubLabel = "hub";
    private const string ConfiguratorLabel = "dfrntdriveconfig";

    public static void AddConfiguratorApi(this IServiceCollection services)
    {
        services.AddOptions<ConfiguratorApiOptions>().BindConfiguration(ConfiguratorApiOptions.SectionName);
        services.AddSingleton<IPostConfigureOptions<ConfiguratorApiOptions>, ConfiguratorUrlFromHubDefault>();

        // No retry handler: quote writes are not idempotent.
        services.AddSingleton<IConfiguratorTokenProvider, ConfiguratorTokenProvider>();
        services.AddHttpClient<IConfiguratorQuoteRequestClient, ConfiguratorQuoteRequestClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
    }

    /// <summary>
    /// Every environment's apps share one domain and differ only by the first label, so the configurator is the Hub's
    /// address with "hub" swapped for "dfrntdriveconfig". Returns null unless the Hub URL is https and starts "hub.".
    /// </summary>
    public static string? ConfiguratorUrlFromHub(string? hubUrl)
    {
        if (!Uri.TryCreate(hubUrl, UriKind.Absolute, out var hub) || hub.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var labels = hub.Host.Split('.');
        if (labels.Length < 2 || !labels[0].Equals(HubLabel, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        labels[0] = ConfiguratorLabel;
        var host = string.Join('.', labels);
        return hub.IsDefaultPort ? $"https://{host}/" : $"https://{host}:{hub.Port}/";
    }

    private sealed class ConfiguratorUrlFromHubDefault(IConfiguration configuration) : IPostConfigureOptions<ConfiguratorApiOptions>
    {
        public void PostConfigure(string? name, ConfiguratorApiOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.BaseUrl))
            {
                options.BaseUrl = ConfiguratorUrlFromHub(configuration["HubUrl"]);
            }
        }
    }
}
