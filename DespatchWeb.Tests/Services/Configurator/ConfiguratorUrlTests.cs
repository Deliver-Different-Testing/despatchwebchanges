using DespatchWeb.Extensions;
using DespatchWeb.Models.Configurator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DespatchWeb.Tests.Services.Configurator;

public sealed class ConfiguratorUrlTests
{
    [Theory]
    [InlineData("https://hub.staging.deliverdifferent.com/", "https://dfrntdriveconfig.staging.deliverdifferent.com/")]
    [InlineData("https://HUB.urgent.deliverdifferent.com", "https://dfrntdriveconfig.urgent.deliverdifferent.com/")]
    [InlineData("https://hub.urgent.deliverdifferent.com/Account/login?x=1", "https://dfrntdriveconfig.urgent.deliverdifferent.com/")]
    [InlineData("https://hub.local.deliverdifferent.com:5001/", "https://dfrntdriveconfig.local.deliverdifferent.com:5001/")]
    public void Hub_url_is_swapped_to_the_configurator(string hubUrl, string expected) =>
        Assert.Equal(expected, ConfiguratorApiServiceCollectionExtensions.ConfiguratorUrlFromHub(hubUrl));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("http://hub.staging.deliverdifferent.com/")]
    [InlineData("https://portal.staging.deliverdifferent.com/")]
    [InlineData("https://hub")]
    [InlineData("https://hubby.staging.deliverdifferent.com/")]
    public void Anything_that_is_not_an_https_hub_host_gives_no_url(string? hubUrl) =>
        Assert.Null(ConfiguratorApiServiceCollectionExtensions.ConfiguratorUrlFromHub(hubUrl));

    private static string? Resolve(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddConfiguratorApi();
        return services.BuildServiceProvider().GetRequiredService<IOptions<ConfiguratorApiOptions>>().Value.BaseUrl;
    }

    [Fact]
    public void Base_url_falls_back_to_the_hub_derived_address() =>
        Assert.Equal("https://dfrntdriveconfig.staging.deliverdifferent.com/",
            Resolve(new() { ["HubUrl"] = "https://hub.staging.deliverdifferent.com/" }));

    [Fact]
    public void An_explicit_base_url_wins() =>
        Assert.Equal("https://configurator.example.com",
            Resolve(new() { ["HubUrl"] = "https://hub.staging.deliverdifferent.com/", ["ConfiguratorApi:BaseUrl"] = "https://configurator.example.com" }));

    [Fact]
    public void No_hub_url_and_no_base_url_stays_unset() => Assert.Null(Resolve(new()));
}
