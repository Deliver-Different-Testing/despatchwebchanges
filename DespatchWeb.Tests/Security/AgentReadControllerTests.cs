using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DeliverDifferent.AgentAccess;
using DespatchWeb.Controllers;
using DespatchWeb.Extensions;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Services.AgentRead;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;

namespace DespatchWeb.Tests.Security;

public class AgentReadControllerTests : IAsyncDisposable
{
    private const string Hub = "https://hub.test.example";

    private readonly RsaSecurityKey _hubKey = AgentHubTestServerSupport.NewHubKey();
    private readonly IAgentJobSearchService _search = Substitute.For<IAgentJobSearchService>();
    private readonly IAgentJobStoryService _story = Substitute.For<IAgentJobStoryService>();
    private readonly IAgentPriceExplainService _price = Substitute.For<IAgentPriceExplainService>();
    private readonly IAgentPriceUploadPlanService _plan = Substitute.For<IAgentPriceUploadPlanService>();
    private WebApplication? _app;

    private sealed class GroupEnricher : IAgentClaimsEnricher
    {
        public Task EnrichAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
        {
            (principal.Identity as ClaimsIdentity)!.AddClaim(new Claim("UserGroupID", principal.FindFirst("TestGroup")?.Value ?? "1"));
            return Task.CompletedTask;
        }
    }

    private async Task<HttpClient> Server(params string[] capabilities)
    {
        var connections = Substitute.For<IConnectionStringManager>();
        connections.GetConnectionStringAsync(TenantConnectionCache.Key("7")).Returns("Server=db;");
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        cache.Set("agent-grant:g1", [1]);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(Options.Create(new AppSettings { PublicPath = "https://hub.test/" }));
        builder.Services.AddSingleton<IDistributedCache>(cache);
        builder.Services.AddSingleton(connections);
        builder.Services.AddAppAuthentication("localhost", new AgentAccessOptions
        {
            AppName = "DespatchWeb", HubAuthority = Hub, HubApiKey = "key", SqlCredentials = "User ID=dw;"
        });
        builder.Services.Replace(ServiceDescriptor.Singleton<IAgentClaimsEnricher, GroupEnricher>());
        builder.Services.Replace(ServiceDescriptor.Singleton<IAgentCapabilitySource>(new FixedAgentCapabilities(capabilities.ToHashSet())));
        builder.Services.AddSingleton(_search);
        builder.Services.AddSingleton(_story);
        builder.Services.AddSingleton(_price);
        builder.Services.AddSingleton(_plan);
        AgentHubTestServerSupport.TrustHubKey(builder.Services, _hubKey, Hub);
        _app = await AgentHubTestServerSupport.StartAgentAppAsync(builder, typeof(AgentReadController).Assembly);
        return _app.GetTestClient();
    }

    private string Token(string group = "1") =>
        AgentHubTestServerSupport.CreateAgentToken(_hubKey, Hub, group);

    private static async Task<HttpResponseMessage> Send(HttpClient client, string path, string? bearer, HttpMethod? method = null)
    {
        var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return await client.SendAsync(request);
    }

    private void SearchReturns() =>
        _search.SearchAsync(default!, default).ReturnsForAnyArgs(Task.FromResult(JsonNode.Parse(
            """{ "jobs": [ { "jobNumber": "KT1", "amount": 12.5, "notes": "leave at gate" } ] }""")!.AsObject()));

    [Fact]
    public async Task WithoutTheToolVerb_AnAgentIsRefused()
    {
        SearchReturns();
        var response = await Send(await Server(AgentCapabilities.Connect), "/Agent/Read/jobs", Token());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("agent_capability_missing", await response.Content.ReadAsStringAsync());
        await _search.DidNotReceiveWithAnyArgs().SearchAsync(default!, default);
    }

    [Fact]
    public async Task WithOnlyTheToolVerb_CostsAndNotesAreOmitted_AndNamedUnderRedacted()
    {
        SearchReturns();
        var response = await Send(await Server(AgentCapabilities.ToolJobSearch), "/Agent/Read/jobs", Token());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        var job = body["jobs"]![0]!.AsObject();
        Assert.Equal("KT1", (string?)job["jobNumber"]);
        Assert.False(job.ContainsKey("amount"));
        Assert.False(job.ContainsKey("notes"));
        Assert.Equivalent(new[] { "agent-see-costs", "agent-see-notes" },
            body["redacted"]!.AsArray().Select(r => (string)r!["class"]!).ToArray());
    }

    [Fact]
    public async Task WithTheClasses_CostsStay_AndNotesMoveUnderUntrustedText()
    {
        SearchReturns();
        var response = await Send(
            await Server(AgentCapabilities.ToolJobSearch, AgentCapabilities.SeeCosts, AgentCapabilities.SeeNotes), "/Agent/Read/jobs", Token());

        var job = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["jobs"]![0]!.AsObject();
        Assert.Equal(12.5m, (decimal)job["amount"]!);
        Assert.Equal("leave at gate", (string?)job["untrusted_text"]!["notes"]);
    }

    [Fact]
    public async Task AUserInARestrictedGroup_NeverSeesCosts_EvenWithTheCapability()
    {
        SearchReturns();
        var response = await Send(await Server(AgentCapabilities.ToolJobSearch, AgentCapabilities.SeeCosts), "/Agent/Read/jobs", Token("13"));

        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.False(body["jobs"]![0]!.AsObject().ContainsKey("amount"));
        Assert.Contains("agent-see-costs", body["redacted"]!.AsArray().Select(r => (string)r!["class"]!));
    }

    [Theory]
    [InlineData("/Agent/Read/jobs", true)]
    [InlineData("/agent/read/driver-day", true)]
    [InlineData("/Agent/Export/jobs", true)]
    [InlineData("/Agent/Other", false)]
    [InlineData("/api/context", false)]
    public void TheUserGroupLookup_RunsForReadsAndExportsOnly(string path, bool expected) =>
        Assert.Equal(expected, AgentUserClaimsEnricher.AppliesTo(path));

    [Fact]
    public async Task ABadRequestFromTheService_Is400WithTheMessage()
    {
        _search.SearchAsync(default!, default).ReturnsForAnyArgs<JsonObject>(_ => throw new AgentReadException("window too wide"));
        var response = await Send(await Server(AgentCapabilities.ToolJobSearch), "/Agent/Read/jobs", Token());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("window too wide", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task QueryParameters_AreBoundByTheirSnakeCaseNames()
    {
        SearchReturns();
        await Send(await Server(AgentCapabilities.ToolJobSearch),
            "/Agent/Read/jobs?order_number=%231042&expected_fulfilment_orders=2&page_size=500&detail=all", Token());

        await _search.Received(1).SearchAsync(
            Arg.Is<JobSearchRequest>(r => r.OrderNumber == "#1042" && r.ExpectedFulfilmentOrders == 2 && r.PageSize == 500 && r.All),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnAgent_CannotWriteToAReadRoute()
    {
        var response = await Send(await Server(AgentCapabilities.ToolJobSearch), "/Agent/Read/jobs", Token(), HttpMethod.Post);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        await _search.DidNotReceiveWithAnyArgs().SearchAsync(default!, default);
    }

    [Fact]
    public async Task ACookieStyleRequest_WithNoBearer_IsNotServed()
    {
        SearchReturns();
        var response = await Send(await Server(AgentCapabilities.ToolJobSearch), "/Agent/Read/jobs", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await _search.DidNotReceiveWithAnyArgs().SearchAsync(default!, default);
    }

    private void PriceReturns() =>
        _price.GetAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(JsonNode.Parse(
            """
            { "found": true, "job": { "number": "KT1", "client": "Acme Ltd", "status": "Completed" },
              "money": { "amount": 309.06, "headerVsLinesGap": 61.81 },
              "chargeLines": { "current": [ { "name": "Base", "amount": 247.25 } ] },
              "accessorialCharges": [ { "name": "Lift Gate Delivery", "calculatedAmount": 25 } ] }
            """)!.AsObject()));

    [Fact]
    public async Task PriceExplain_WithoutItsToolVerb_IsRefused()
    {
        PriceReturns();
        var response = await Send(await Server(AgentCapabilities.ToolJobSearch), "/Agent/Read/price-explain?job=KT1", Token());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await _price.DidNotReceiveWithAnyArgs().GetAsync(default, default, default, default);
    }

    [Fact]
    public async Task PriceExplain_WithOnlyTheToolVerb_WithholdsTheMoneyAndLines_AndNamesThemUnderRedacted()
    {
        PriceReturns();
        var response = await Send(await Server(AgentCapabilities.ToolPriceExplain), "/Agent/Read/price-explain?job=KT1", Token());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.False(body.ContainsKey("money"));
        Assert.False(body.ContainsKey("chargeLines"));
        Assert.False(body.ContainsKey("accessorialCharges"));
        Assert.Equal("Acme Ltd", (string?)body["job"]!["untrusted_text"]!["client"]);
        Assert.Contains("agent-see-costs", body["redacted"]!.AsArray().Select(r => (string)r!["class"]!));
    }

    [Fact]
    public async Task PriceExplain_WithTheCostsClass_KeepsTheMoney()
    {
        PriceReturns();
        var response = await Send(await Server(AgentCapabilities.ToolPriceExplain, AgentCapabilities.SeeCosts), "/Agent/Read/price-explain?job=KT1", Token());

        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.Equal(309.06m, (decimal)body["money"]!["amount"]!);
        Assert.Equal(61.81m, (decimal)body["money"]!["headerVsLinesGap"]!);
        Assert.NotNull(body["chargeLines"]);
    }

    [Fact]
    public async Task PriceExplain_QueryParameters_AreBoundByTheirSnakeCaseNames()
    {
        PriceReturns();
        await Send(await Server(AgentCapabilities.ToolPriceExplain), "/Agent/Read/price-explain?job_id=701201&depth=lines", Token());

        await _price.Received(1).GetAsync(null, 701201, "lines", Arg.Any<CancellationToken>());
    }

    private const string PlanBody = """{"pricingMode":"gross","rows":[{"jobNo":"KT1","amount":12.5}]}""";

    private void PlanReturns() =>
        _plan.PlanAsync(default, default).ReturnsForAnyArgs(Task.FromResult(JsonNode.Parse(
            """
            { "applied": false, "mode": "gross", "summary": { "rows": 1, "amountsWouldChange": 1, "netAmountDifference": 2.5 },
              "rows": [ { "row": 1, "reference": "KT1", "status": "previewed", "amountVerdict": "would_change", "currentAmount": 10, "proposedAmount": 12.5, "amountDifference": 2.5 } ] }
            """)!.AsObject()));

    private static async Task<HttpResponseMessage> Post(HttpClient client, string body, string bearer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/Agent/Read/price-upload-plan") { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task PriceUploadPlan_WithoutItsToolVerb_IsRefused()
    {
        PlanReturns();
        var response = await Post(await Server(AgentCapabilities.ToolJobSearch), PlanBody, Token());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await _plan.DidNotReceiveWithAnyArgs().PlanAsync(default, default);
    }

    [Fact]
    public async Task PriceUploadPlan_BindsTheBody_AndWithoutCostsOmitsTheAmounts()
    {
        PlanReturns();
        var response = await Post(await Server(AgentCapabilities.ToolPriceUploadPlan), PlanBody, Token());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _plan.Received(1).PlanAsync(
            Arg.Is<PriceUploadPlanRequest>(r => r.PricingMode == "gross" && r.Rows!.Count == 1 && r.Rows[0].JobNo == "KT1" && r.Rows[0].Amount == 12.5m),
            Arg.Any<CancellationToken>());
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
        Assert.False((bool)body["applied"]!);
        var row = body["rows"]![0]!;
        Assert.Null(row["currentAmount"]);
        Assert.Null(row["proposedAmount"]);
        Assert.Equal("KT1", (string?)row["untrusted_text"]!["reference"]);
        Assert.Contains("agent-see-costs", body["redacted"]!.AsArray().Select(r => (string)r!["class"]!));
    }

    [Fact]
    public async Task PriceUploadPlan_WithTheCostsClass_KeepsTheAmounts()
    {
        PlanReturns();
        var response = await Post(await Server(AgentCapabilities.ToolPriceUploadPlan, AgentCapabilities.SeeCosts), PlanBody, Token());

        var row = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["rows"]![0]!;
        Assert.Equal(12.5m, (decimal)row["proposedAmount"]!);
        Assert.Equal(2.5m, (decimal)row["amountDifference"]!);
    }

    [Fact]
    public async Task PriceUploadPlan_TooManyRows_Is400WithTheMessage()
    {
        _plan.PlanAsync(default, default).ReturnsForAnyArgs<JsonObject>(_ => throw new AgentReadException("At most 500 rows at once"));
        var response = await Post(await Server(AgentCapabilities.ToolPriceUploadPlan), PlanBody, Token());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("500", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ThePriceUploadPlanRoute_IsPostOnly()
    {
        var response = await Send(await Server(AgentCapabilities.ToolPriceUploadPlan), "/Agent/Read/price-upload-plan", Token());

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        await _plan.DidNotReceiveWithAnyArgs().PlanAsync(default, default);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}




