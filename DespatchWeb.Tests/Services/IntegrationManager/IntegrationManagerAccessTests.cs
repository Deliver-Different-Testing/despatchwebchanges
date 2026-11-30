using System.Security.Claims;
using DespatchWeb.Services.IntegrationManager;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace DespatchWeb.Tests.Services.IntegrationManager;

public sealed class IntegrationManagerAccessTests
{
    private readonly IHttpContextAccessor _accessor = Substitute.For<IHttpContextAccessor>();
    private readonly IWebHostEnvironment _environment = Substitute.For<IWebHostEnvironment>();
    private readonly IIntegrationManagerTokenProvider _tokens = Substitute.For<IIntegrationManagerTokenProvider>();

    public IntegrationManagerAccessTests() => _environment.EnvironmentName.Returns("Production");

    private IntegrationManagerAccess Sut(string? baseUrl = null) =>
        new(_accessor, _environment, _tokens, Options.Create(new IntegrationManagerOptions {BaseUrl = baseUrl}));

    private static Claim[] User(string tenant = "7") =>
    [
        new("CurrentTenantID", tenant),
        new("UserID", "u-1"),
        new("ClientID", "42"),
        new("TimeZone", "New Zealand Standard Time"),
        new(ClaimTypes.Name, "jo@example.com")
    ];

    private void SignedIn(string host, params Claim[] claims)
    {
        var context = new DefaultHttpContext {User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))};
        context.Request.Host = new HostString(host);
        _accessor.HttpContext.Returns(context);
    }

    [Fact]
    public async Task InProduction_TheUrlIsTheHostWithDespatchSwappedForIntegrationmanager_OverHttps()
    {
        SignedIn("despatch.acme.deliverdifferent.com:8443", User());
        _tokens.GetTokenAsync(default!, default!, default).ReturnsForAnyArgs("t-1");

        var (url, token) = await Sut().ResolveAsync("test", CancellationToken.None);

        Assert.Equal("https://integrationmanager.acme.deliverdifferent.com", url);
        Assert.Equal("t-1", token);
    }

    [Fact]
    public async Task TheExchangeCarriesTheSignedInUsersDetails_AndNoConnectionString()
    {
        SignedIn("despatch.acme.deliverdifferent.com", [.. User(), new Claim("Connection", "secret-conn")]);

        await Sut().ResolveAsync("test", CancellationToken.None);

        await _tokens.Received(1).GetTokenAsync("https://integrationmanager.acme.deliverdifferent.com",
            Arg.Is<ExchangeContext>(c => c.TenantId == 7 && c.UserId == "u-1" && c.ClientId == 42
                                         && c.TimeZone == "New Zealand Standard Time" && c.UserName == "jo@example.com"),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("despatch.evil.com")]
    [InlineData("despatch.deliverdifferent.com.evil.com")]
    [InlineData("localhost:5000")]
    [InlineData("acme.deliverdifferent.com")]
    public async Task AHostThatIsNotUnderATrustedDomain_OrHasNoDespatchToSwap_GetsNoUrlAndNoToken(string host)
    {
        SignedIn(host, User());

        var (url, token) = await Sut().ResolveAsync("test", CancellationToken.None);

        Assert.Null(url);
        Assert.Null(token);
        await _tokens.DidNotReceiveWithAnyArgs().GetTokenAsync(default!, default!, default);
    }

    [Fact]
    public async Task WithNoTenantOnTheUser_ThereIsAUrlButNoToken()
    {
        SignedIn("despatch.acme.deliverdifferent.com", new Claim(ClaimTypes.Name, "jo@example.com"));

        var (url, token) = await Sut().ResolveAsync("test", CancellationToken.None);

        Assert.NotNull(url);
        Assert.Null(token);
        await _tokens.DidNotReceiveWithAnyArgs().GetTokenAsync(default!, default!, default);
    }

    [Fact]
    public async Task WhenTheExchangeYieldsNothing_ThereIsNoToken_AndNoLocalFallbackInProduction()
    {
        SignedIn("despatch.acme.deliverdifferent.com", [.. User(), new Claim("Connection", "conn")]);
        _tokens.GetTokenAsync(default!, default!, default).ReturnsForAnyArgs((string?)null);

        var (url, token) = await Sut().ResolveAsync("test", CancellationToken.None);

        Assert.NotNull(url);
        Assert.Null(token);
    }

    [Fact]
    public async Task InDevelopment_TheUrlComesFromTheEnvironmentVariable_AndTheLocalTokenIsMinted()
    {
        Environment.SetEnvironmentVariable("IntegrationManagerUrl", "https://im.example");
        Environment.SetEnvironmentVariable("JWTSecretKey", "0123456789abcdef0123456789abcdef");
        Environment.SetEnvironmentVariable("ClaimsKey", Convert.ToBase64String(new byte[32]));
        Environment.SetEnvironmentVariable("Issuer", "test-issuer");
        Environment.SetEnvironmentVariable("Audience", "test-audience");
        _environment.EnvironmentName.Returns("Development");
        SignedIn("localhost:5000", [.. User(), new Claim("Connection", "conn")]);

        var (url, token) = await Sut().ResolveAsync("test", CancellationToken.None);

        Assert.Equal("https://im.example", url);
        Assert.False(string.IsNullOrEmpty(token));
        await _tokens.DidNotReceiveWithAnyArgs().GetTokenAsync(default!, default!, default);
    }

    [Fact]
    public async Task APinnedBaseUrl_IsUsedInsteadOfTheRequestHost()
    {
        SignedIn("despatch.other-tenant.deliverdifferent.com", User());
        _tokens.GetTokenAsync(default!, default!, default).ReturnsForAnyArgs("t-1");

        var (url, _) = await Sut("https://integrationmanager.acme.deliverdifferent.com/").ResolveAsync("test", CancellationToken.None);

        Assert.Equal("https://integrationmanager.acme.deliverdifferent.com", url);
        await _tokens.Received(1).GetTokenAsync("https://integrationmanager.acme.deliverdifferent.com", Arg.Any<ExchangeContext>(), Arg.Any<CancellationToken>());
    }
}