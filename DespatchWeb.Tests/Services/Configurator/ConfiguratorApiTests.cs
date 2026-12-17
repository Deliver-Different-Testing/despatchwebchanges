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

    public ConfiguratorApiTests()
    {
        File.WriteAllText(_assertionPath, "assertion-1\n");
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
        new(Options(secret, baseUrl, path), AutoMateTestEnv.Environment(environment));

    [Fact]
    public async Task Deployed_sends_the_projected_token_itself_with_no_exchange()
    {
        Assert.Equal("assertion-1", await Provider().GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_token_the_kubelet_has_rotated_is_picked_up_on_the_next_call()
    {
        var provider = Provider();
        await provider.GetTokenAsync(TestContext.Current.CancellationToken);

        File.WriteAllText(_assertionPath, "assertion-2\n");

        Assert.Equal("assertion-2", await provider.GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Development_uses_the_client_secret_and_production_ignores_it()
    {
        Assert.Equal("dev", await Provider(secret: "dev", environment: "Development", path: Path.Combine(Path.GetTempPath(), "no-such-token"))
            .GetTokenAsync(TestContext.Current.CancellationToken));

        var missing = Provider(secret: "dev", environment: "Production", path: Path.Combine(Path.GetTempPath(), "no-such-token"));
        Assert.False(missing.IsConfigured);
        Assert.Null(await missing.GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Without_a_base_url_no_token_is_given()
    {
        var provider = Provider(baseUrl: null);

        Assert.False(provider.IsConfigured);
        Assert.Null(await provider.GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_empty_or_unreadable_token_file_gives_no_token()
    {
        File.WriteAllText(_assertionPath, "  \n");

        Assert.Null(await Provider().GetTokenAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_client_sends_the_bearer_token_and_the_acting_user()
    {
        var tokens = Substitute.For<IConfiguratorTokenProvider>();
        tokens.IsConfigured.Returns(true);
        tokens.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("t1");
        var api = new FakeHandler { Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") } };
        var client = new ConfiguratorQuoteRequestClient(new HttpClient(api), tokens, Options(), AutoMateTestEnv.Environment("Production"));

        var result = await client.SendAsync(HttpMethod.Get, "?jobId=5", null, 77, TestContext.Current.CancellationToken);

        Assert.Equal(200, result.Status);
        var request = Assert.Single(api.Requests);
        Assert.Equal(BaseUrl + "/api/v1/service/job-quote-requests?jobId=5", request.Uri);
        Assert.Equal("Bearer t1", request.Authorization);
        Assert.Equal("77", request.ActingUser);
    }

    [Fact]
    public async Task A_401_is_returned_once_without_a_retry()
    {
        var tokens = Substitute.For<IConfiguratorTokenProvider>();
        tokens.IsConfigured.Returns(true);
        tokens.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("t");
        var api = new FakeHandler { Responder = _ => new HttpResponseMessage(HttpStatusCode.Unauthorized) };
        var client = new ConfiguratorQuoteRequestClient(new HttpClient(api), tokens, Options(), AutoMateTestEnv.Environment("Production"));

        var result = await client.SendAsync(HttpMethod.Post, "/3/choose", null, 1, TestContext.Current.CancellationToken);

        Assert.Equal(401, result.Status);
        Assert.Single(api.Requests);
    }

    [Theory]
    [InlineData("http://configurator.example.com", "Production", false)]
    [InlineData("http://localhost:5000", "Development", true)]
    [InlineData("https://configurator.example.com", "Production", true)]
    [InlineData("ftp://configurator.example.com", "Development", false)]
    [InlineData("configurator.example.com", "Development", false)]
    public async Task The_base_url_must_be_https_outside_development(string baseUrl, string environment, bool sent)
    {
        var tokens = Substitute.For<IConfiguratorTokenProvider>();
        tokens.IsConfigured.Returns(true);
        tokens.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("t");
        var api = new FakeHandler { Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]") } };
        var client = new ConfiguratorQuoteRequestClient(new HttpClient(api), tokens, Options(baseUrl: baseUrl), AutoMateTestEnv.Environment(environment));

        var result = await client.SendAsync(HttpMethod.Get, "", null, 1, TestContext.Current.CancellationToken);

        Assert.Equal(sent ? 200 : 503, result.Status);
        Assert.Equal(sent ? 1 : 0, api.Requests.Count());
    }

    [Fact]
    public async Task An_unreachable_or_unconfigured_configurator_reads_as_unavailable()
    {
        var tokens = Substitute.For<IConfiguratorTokenProvider>();
        tokens.IsConfigured.Returns(false);
        var client = new ConfiguratorQuoteRequestClient(new HttpClient(new FakeHandler()), tokens, Options(), AutoMateTestEnv.Environment("Production"));

        Assert.Equal(503, (await client.SendAsync(HttpMethod.Get, "", null, 1, TestContext.Current.CancellationToken)).Status);

        tokens.IsConfigured.Returns(true);
        tokens.GetTokenAsync(Arg.Any<CancellationToken>()).Returns("t");
        var down = new FakeHandler { Responder = _ => throw new HttpRequestException("down") };
        var unreachable = new ConfiguratorQuoteRequestClient(new HttpClient(down), tokens, Options(), AutoMateTestEnv.Environment("Production"));

        Assert.Equal(503, (await unreachable.SendAsync(HttpMethod.Get, "", null, 1, TestContext.Current.CancellationToken)).Status);
    }

    private static AgentQuoteRequestsController Controller(
        IConfiguratorQuoteRequestClient configurator, bool agentScoped = false, string? userId = "9", DespatchWeb.Services.AgentCost.ILineCostStore? store = null)
    {
        var scope = Substitute.For<IScopeProvider>();
        scope.Scope.Returns(agentScoped ? new ScopeContext(ClientTypeId: 7, ClientId: null, NpAgentId: 4) : new ScopeContext(ClientTypeId: 4, ClientId: null, NpAgentId: null));
        var identity = new ClaimsIdentity(userId is null ? [] : [new Claim("UserID", userId)], "test");
        return new AgentQuoteRequestsController(configurator, scope, store ?? Substitute.For<DespatchWeb.Services.AgentCost.ILineCostStore>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } }
        };
    }

    private static void LegsFor(IConfiguratorQuoteRequestClient configurator, int jobId, int quoteId, int legJobId) =>
        configurator.SendAsync(HttpMethod.Get, $"?jobId={jobId}", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(200, $$"""{"legs":[{"jobId":{{legJobId}},"replies":[{"quoteId":{{quoteId}}}]}]}"""));

    [Fact]
    public async Task The_controller_passes_the_acting_user_and_returns_the_configurators_answer()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        LegsFor(configurator, 55, 12, 55);
        configurator.SendAsync(HttpMethod.Post, "/12/choose", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(200, "[{\"legType\":\"Pickup\"}]"));

        var result = await Controller(configurator).Choose(12, 55, TestContext.Current.CancellationToken);

        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal(200, content.StatusCode);
        Assert.Equal("[{\"legType\":\"Pickup\"}]", content.Content);
    }

    [Theory]
    [InlineData("choose")]
    [InlineData("unchoose")]
    public async Task Changing_the_choice_is_refused_once_the_quotes_job_has_an_agent(string action)
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        LegsFor(configurator, 400, 12, 55);
        var store = Substitute.For<DespatchWeb.Services.AgentCost.ILineCostStore>();
        store.JobHasAgentAsync(55, Arg.Any<CancellationToken>()).Returns(true);
        var controller = Controller(configurator, store: store);

        var result = action == "choose"
            ? await controller.Choose(12, 400, TestContext.Current.CancellationToken)
            : await controller.Unchoose(12, 400, TestContext.Current.CancellationToken);

        Assert.Equal(409, Assert.IsType<ConflictObjectResult>(result).StatusCode);
        await configurator.DidNotReceive().SendAsync(HttpMethod.Post, Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_guard_checks_the_job_behind_the_quote_not_the_job_id_the_caller_sent()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        LegsFor(configurator, 400, 12, 55);
        var store = Substitute.For<DespatchWeb.Services.AgentCost.ILineCostStore>();
        store.JobHasAgentAsync(55, Arg.Any<CancellationToken>()).Returns(true);

        var result = await Controller(configurator, store: store).Unchoose(12, 400, TestContext.Current.CancellationToken);

        Assert.IsType<ConflictObjectResult>(result);
        await store.DidNotReceive().JobHasAgentAsync(400, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_quote_that_is_not_on_the_named_job_is_not_found()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        LegsFor(configurator, 400, 99, 55);

        var result = await Controller(configurator).Unchoose(12, 400, TestContext.Current.CancellationToken);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task Unchoose_needs_the_job_id()
    {
        var result = await Controller(Substitute.For<IConfiguratorQuoteRequestClient>()).Unchoose(12, 0, TestContext.Current.CancellationToken);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task The_controller_forwards_unchoose_and_returns_the_legs()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        LegsFor(configurator, 55, 12, 55);
        configurator.SendAsync(HttpMethod.Post, "/12/unchoose", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(200, "{\"legs\":[]}"));

        var result = await Controller(configurator).Unchoose(12, 55, TestContext.Current.CancellationToken);

        var content = Assert.IsType<ContentResult>(result);
        Assert.Equal(200, content.StatusCode);
        Assert.Equal("{\"legs\":[]}", content.Content);
    }

    [Fact]
    public async Task The_controller_forwards_agent_search_with_the_values_url_encoded()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        configurator.SendAsync(HttpMethod.Get, "/agents?airport=LAX&area=St%20Louis%26MO", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(200, "[]"));

        var result = await Controller(configurator).SearchAgents("LAX", "St Louis&MO", TestContext.Current.CancellationToken);

        Assert.Equal("[]", Assert.IsType<ContentResult>(result).Content);
    }

    [Fact]
    public async Task The_controller_omits_blank_agent_search_values()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
        configurator.SendAsync(HttpMethod.Get, "/agents?area=63101", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(200, "[]"));

        var result = await Controller(configurator).SearchAgents(null, "63101", TestContext.Current.CancellationToken);

        Assert.IsType<ContentResult>(result);
    }

    [Fact]
    public async Task The_controller_refuses_agent_scoped_callers_and_users_without_an_id()
    {
        var configurator = Substitute.For<IConfiguratorQuoteRequestClient>();

        Assert.IsType<ForbidResult>(await Controller(configurator, agentScoped: true).Choose(1, 55, TestContext.Current.CancellationToken));
        Assert.IsType<ForbidResult>(await Controller(configurator, userId: null).Choose(1, 55, TestContext.Current.CancellationToken));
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
            var controller = new AgentQuoteRequestsController(configurator, provider, Substitute.For<DespatchWeb.Services.AgentCost.ILineCostStore>())
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("UserID", "9")], "test")) }
                }
            };

            Assert.IsType<ForbidResult>(await controller.Choose(1, 55, TestContext.Current.CancellationToken));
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
        LegsFor(configurator, 55, 3, 55);
        configurator.SendAsync(HttpMethod.Post, "/3/choose", null, 9, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(upstream, "{}"));

        var result = await Controller(configurator).Choose(3, 55, TestContext.Current.CancellationToken);

        Assert.Equal(expected, ((IStatusCodeActionResult)result).StatusCode);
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