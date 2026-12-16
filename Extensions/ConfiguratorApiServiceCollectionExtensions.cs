using DespatchWeb.Models.Configurator;
using DespatchWeb.Services.Configurator;

namespace DespatchWeb.Extensions;

public static class ConfiguratorApiServiceCollectionExtensions
{
    public static void AddConfiguratorApi(this IServiceCollection services)
    {
        services.AddOptions<ConfiguratorApiOptions>().BindConfiguration(ConfiguratorApiOptions.SectionName);

        // No retry handler: quote writes are not idempotent.
        services.AddSingleton<IConfiguratorTokenProvider, ConfiguratorTokenProvider>();
        services.AddHttpClient<IConfiguratorQuoteRequestClient, ConfiguratorQuoteRequestClient>(c => c.Timeout = TimeSpan.FromSeconds(20));
    }
}
