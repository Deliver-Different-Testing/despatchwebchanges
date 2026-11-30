using DespatchWeb.Services.IntegrationManager;

namespace DespatchWeb.Extensions;

public static class IntegrationManagerServiceCollectionExtensions
{
    public static IServiceCollection AddIntegrationManagerAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IntegrationManagerOptions>().Bind(configuration.GetSection(IntegrationManagerOptions.SectionName));
        services.AddHttpClient(nameof(IntegrationManagerTokenProvider));
        services.AddSingleton<IIntegrationManagerTokenProvider>(sp => new IntegrationManagerTokenProvider(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IntegrationManagerTokenProvider)),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<IntegrationManagerOptions>>(),
            TimeProvider.System));
        services.AddSingleton<IIntegrationManagerAccess, IntegrationManagerAccess>();
        return services;
    }
}
