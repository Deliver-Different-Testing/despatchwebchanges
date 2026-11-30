using DespatchWeb.Services.IntegrationManager;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace DespatchWeb.Tests.Helpers;

internal static class TestIntegrationManagerAccess
{
    /// <summary>The real access service with the exchange stubbed out; in Development it mints the local token, as before.</summary>
    public static IntegrationManagerAccess Create(IHttpContextAccessor accessor, IWebHostEnvironment environment) =>
        new(accessor, environment, Substitute.For<IIntegrationManagerTokenProvider>(), Options.Create(new IntegrationManagerOptions()));
}
