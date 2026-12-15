using System.Net;
using System.Security.Claims;
using System.Text;
using DespatchWeb.Controllers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Configurator;
using DespatchWeb.Services.AutoMate;
using DespatchWeb.Services.Configurator;
using DespatchWeb.Tests.Services.AutoMate;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace DespatchWeb.Tests.Services.Configurator;

public sealed class ConfiguratorApiTests : IDisposable
{
    private const string BaseUrl = "https://configurator.example.com";

    private readonly string _assertionPath = Path.Combine(Path.GetTempPath(), $"configurator-token-{Guid.NewGuid():N}");
    private readonly FakeHandler _handler = new();
    private readonly ManualTimeProvider _time = new();
    private readonly IHttpClientFactory _factory = Substitute.For<IHttpClientFactory>();

    public ConfiguratorApiTests()
    {
        File.WriteAllText(_assertionPath, "assertion-1\n");
        _handler.Responder = _ => Token("t1");
        _factory.CreateClient(ConfiguratorTokenProvider.HttpClientName).Returns(_ => new HttpClient(_handler));
    }

    public void Dispose()
    {
        if (File.Exists(_assertionPath))
        {
            File.Delete(_assertionPath);
        }
    }

    private IOptions<ConfiguratorApiOptions> Options(string? secret = null, string? baseUrl = BaseUrl, string? path = null) =>
        Microsoft.Extensions.Options.Options.Create(
            new ConfiguratorApiOptions { BaseUrl = baseUrl, AssertionPath = path ?? _assertionPath, ClientSecret = secret });

    private ConfiguratorTokenProvider Provider(string? secret = null, string environment = "Production", string? baseUrl = BaseUrl, string? path = null) =>
        new(_factory, Options(secret, baseUrl, path), AutoMateTestEnv.Environment(environment), _time);

    private static HttpResponseMessage Token(string token, int expiresIn = 3600) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                $$"""{"access_token":"{{token}}","token_type":"Bearer","expires_in":{{expiresIn}}}""", Encoding.UTF8, "application/json")
        };

    [Fact]
    public async Task Deployed_exchanges_the_projected_token_for_the_configurator_audience_and_caches_it()
    {
        var provider = Provider();

        Assert.Equal("t1", await provider.GetTokenAsync(TestContext.Current.CancellationToken));
        Assert.Equal("t1", await provider.GetTokenAsync(TestContext.Current.CancellationToken));

        var request = Assert.Single(_handler.Requests);
        Assert.Equal(BaseUrl + "/api/v1/service/token", request.Uri);
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange", request.Body);
        Assert.Contains("subject_token=assertion-1", request.Body);
        Assert.Contains("audience=configurator", request.Body);
        Assert.Null(request.Authorization);
    }

    [Fact]
    public async Task A_token_close_to_expiry_is_fetched_again()
    {
        var provider = Provider();
        await provider.GetTokenAsync(TestContext.Current.CancellationToken);

        _time.Advance(TimeSpan.FromMinutes(56));
        await provider.GetTokenAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task Development_uses_the_client_secret_and_production_ignores_it()
    {
        await Provider(secret: "dev", environment: "Development").GetTokenAsync(TestContext.Current.CancellationToken);

        var body = Assert.Single(_handler.Requests).Body;
        Assert.Contains("grant_type=client_credentials", body);
        Assert.Contains("client_secret=dev", body);

        var missing = Provider(secret: "dev", environment: "Production", path: Path.Combine(Path.GetTempPath(), "no-such-token"));
        Assert.False(missing.IsConfigured);
        Assert.Null(await missing.GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Without_a_base_url_nothing_is_sent()
    {
        var provider = Provider(baseUrl: null);

        Assert.False(provider.IsConfigured);
        Assert.Null(await provider.GetTokenAsync(TestContext.Current.CancellationToken));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task A_refused_exchange_gives_no_token()
    {
        _handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized);

        Assert.Null(await Provider().GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_client_sends_the_bearer_token_and_the_acting_user()
    {
        var tokens = Substitute.For<IConfiguratorTokenProvider>();
        tokens.IsConfigured.Returns(true);
        tokens.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("t1");
        var api = new FakeHandler { Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") } };
        var client = new ConfiguratorQuoteRequestClient(new HttpClient(api), tokens, Options());

        var result = await client.SendAsync(HttpMethod.Get, "?jobId=5", null, 77, TestContext.Current.CancellationToken);

        Assert.Equal(200, result.Status);
        var request = Assert.Single(api.Requests);
        Assert.Equal(BaseUrl + "/api/v1/service/job-quote-requests?jobId=5", request.Uri);
        Assert.Equal("Bearer t1", request.Authorization);
        Assert.Equal("77", request.ActingUser);
    }

    [Fact]
    public async Task A_401_refreshes_the_token_once_and_retries()
    {
        var tokens = Substitute.For<IConfiguratorTokenProvider>();
        tokens.IsConfigured.Returns(true);
        tokens.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("old", "new");
        var calls = 0;
        var api = new FakeHandler { Responder = _ => new HttpResponseMessage(++calls == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK) };
        var client = new ConfiguratorQuoteRequestClient(new HttpClient(api), tokens, Options());

        var result = await client.SendAsync(HttpMethod.Post, "/3/choose", null, 1, TestContext.Current.CancellationToken);

        Assert.Equal(200, result.Status);
        tokens.Received(1).Invalidate();
        Assert.Equal(["Bearer old", "Bearer new"], api.Requests.Select(r => r.Authorization));
    }

    [Fact]
    public async Task An_unreachable_or_unconfigured_configurator_reads_as_unavailable()
    {
        var tokens = Substitute.For<IConfiguratorTokenProvider>();
        tokens.IsConfigured.Returns(false);
        var client = new ConfiguratorQuoteRequestClient(new HttpClient(new FakeHandler()), tokens, Options());

        Assert.Equal(503, (await client.SendAsync(HttpMethod.Get, "", null, 1, TestContext.Current.CancellationToken)).Status);

        tokens.IsConfigured.Returns(true);
        tokens.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("t");
        var down = new FakeHandler { Responder = _ => throw new HttpRequestException("down") };
        var unreachable = new ConfiguratorQuoteRequestClient(new HttpClient(down), tokens, Options());

        Assert.Equal(503, (await unreachable.SendAsync(HttpMethod.Get, "", null, 1, TestContext.Current.CancellationToken)).Status);
    }

    private static AgentQuoteRequestsController Controller(
        IConfiguratorQuoteRequestClient configurator, bool agentScoped = false, string? userId = "9")
    {
        var scope = Substitute.For<IScopeProvider>();
        scope.Scope.Returns(agentScoped ? new ScopeContext(ClientTypeId: 7, ClientId: null, NpAgentId: 4) : new ScopeContext(ClientTypeId: 4, ClientId: null, NpAgentId: null));
        var identity = new ClaimsIdentity(userId is null ? [] : [new Claim("UserID", userId)], "test");
        return new AgentQuoteRequestsController(configurator, scope)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } }
        };
    }

    [Fact]
    public async Task The_controller_passes_the_acting_user_and_returns_the_configurators_answer()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        configurator.SendAsync(HttpMethod.Post, "/12/choose", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(200, "[{\"legType\":\"Pickup\"}]"));

        var result = await Controller(configurator).Choose(12, TestContext.Current.CancellationToken);

        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal(200, content.StatusCode);
        Assert.Equal("[{\"legType\":\"Pickup\"}]", content.Content);
    }

    [Fact]
    public async Task The_controller_refuses_agent_scoped_callers_and_users_without_an_id()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();

        Assert.IsType<ForbidResult>(await Controller(configurator, agentScoped: true).Choose(1, TestContext.Current.CancellationToken));
        Assert.IsType<ForbidResult>(await Controller(configurator, userId: null).Choose(1, TestContext.Current.CancellationToken));
        await configurator.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task The_controller_refuses_customers_branch_limited_staff_and_a_missing_scope()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();

        foreach (var scope in new ScopeContext?[]
                 {
                     new(ClientTypeId: 1, ClientId: null, NpAgentId: null),
                     new(ClientTypeId: 2, ClientId: 7, NpAgentId: null),
                     new(ClientTypeId: null, ClientId: null, NpAgentId: null),
                     new(ClientTypeId: 4, ClientId: null, NpAgentId: null, BranchIds: [1]),
                     null
                 })
        {
            var provider = Substitute.For<IScopeProvider>();
            provider.Scope.Returns(scope);
            var controller = new AgentQuoteRequestsController(configurator, provider)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("UserID", "9")], "test")) }
                }
            };

            Assert.IsType<ForbidResult>(await controller.Choose(1, TestContext.Current.CancellationToken));
        }

        await configurator.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default, default, default);
    }

    [Theory]
    [InlineData(401, 503)]
    [InlineData(403, 503)]
    [InlineData(500, 503)]
    [InlineData(504, 504)]
    [InlineData(400, 400)]
    [InlineData(404, 404)]
    public async Task The_controller_never_passes_a_service_link_failure_to_the_browser_as_its_own_status(int upstream, int expected)
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        configurator.SendAsync(HttpMethod.Post, "/3/choose", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(upstream, "{}"));

        var result = await Controller(configurator).Choose(3, TestContext.Current.CancellationToken);

        Assert.Equal(expected, ((IStatusCodeActionResult)result).StatusCode);
    }

    [Fact]
    public async Task A_failed_token_exchange_is_not_retried_on_every_call()
    {
        _handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        var provider = Provider();

        Assert.Null(await provider.GetTokenAsync(TestContext.Current.CancellationToken));
        Assert.Null(await provider.GetTokenAsync(TestContext.Current.CancellationToken));
        Assert.Single(_handler.Requests);

        _time.Advance(TimeSpan.FromSeconds(20));
        _handler.Responder = _ => Token("t2");
        Assert.Equal("t2", await provider.GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_controller_hides_the_detail_when_the_configurator_is_unavailable()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        configurator.SendAsync(Arg.Any<HttpMethod>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ConfiguratorResult.Unavailable);

        var result = await Controller(configurator).GetForJob(5, TestContext.Current.CancellationToken);

        Assert.Equal(503, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    private sealed record Captured(string Uri, string? Authorization, string? ActingUser, string Body);

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = [];

        public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Captured(
                request.RequestUri!.ToString(),
                request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("X-Acting-User-Id", out var v) ? v.Single() : null,
                body));
            return Responder(request);
        }
    }
}
