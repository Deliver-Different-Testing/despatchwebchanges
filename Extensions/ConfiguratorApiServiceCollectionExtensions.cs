using DespatchWeb.Models.Configurator;
using DespatchWeb.Services.Configurator;

namespace DespatchWeb.Extensions;

public static class ConfiguratorApiServiceCollectionExtensions
{
    public static void AddConfiguratorApi(this IServiceCollection services)
    {
        services.AddOptions<ConfiguratorApiOptions>().BindConfiguration(ConfiguratorApiOptions.SectionName);
        services.AddSingleton(TimeProvider.System);

        // No retry handler: the client retries once itself, on an expired token only.
        services.AddSingleton<IConfiguratorTokenProvider, ConfiguratorTokenProvider>();
        services.AddHttpClient(ConfiguratorTokenProvider.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(5));
        services.AddHttpClient<IConfiguratorQuoteRequestClient, ConfiguratorQuoteRequestClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
    }
}
