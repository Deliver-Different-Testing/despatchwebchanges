#nullable enable
namespace DespatchWeb.Models.Configurator;

public sealed class ConfiguratorApiOptions
{
    public const string SectionName = "ConfiguratorApi";

    /// <summary>
    /// The tenant's configurator, e.g. https://configurator.urgent.deliverdifferent.com. Set per environment, never
    /// taken from the request Host header: the service-account token is sent to this address.
    /// </summary>
    public string? BaseUrl { get; set; }

    public string ClientId { get; set; } = "despatchweb";

    /// <summary>The projected token whose audience is "configurator".</summary>
    public string AssertionPath { get; set; } = "/var/run/secrets/dfrnt/configurator-token";

    /// <summary>Development only: sent in place of the Kubernetes token when there is no cluster.</summary>
    public string? ClientSecret { get; set; }
}
