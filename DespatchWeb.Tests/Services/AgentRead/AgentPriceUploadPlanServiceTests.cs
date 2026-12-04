using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using DeliverDifferent.AgentAccess;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Services.AgentRead;
using NSubstitute;

namespace DespatchWeb.Tests.Services.AgentRead;

public class AgentPriceUploadPlanServiceTests
{
    private static readonly JsonObject Fixture = AgentFixture.Load("price_upload_plan");

    private readonly IJobQueryRepository _jobs = Substitute.For<IJobQueryRepository>();
    private readonly IPricingPermissionService _permissions = Substitute.For<IPricingPermissionService>();
    private readonly AgentPriceUploadPlanService _service;

    public AgentPriceUploadPlanServiceTests()
    {
        _service = new AgentPriceUploadPlanService(_jobs, _permissions);
        _permissions.CanBulkUpdatePricesAsync().Returns(true);
        _permissions.CanUsePricingModeAsync("gross").Returns(true);

        var ids = Fixture["ids"]!.AsObject().ToDictionary(p => p.Key, p => (int)p.Value!);
        _jobs.GetJobIdByNumberAsync(default!).ReturnsForAnyArgs(ci => ids.TryGetValue(ci.Arg<string>(), out var id) ? id : null);

        var outOfScope = Fixture["outOfScope"]!.AsArray().Select(n => (int)n!).ToHashSet();
        _permissions.ValidateJobsAccessAsync(default!).ReturnsForAnyArgs(ci =>
            Task.FromResult<IReadOnlyList<int>>([.. ci.Arg<IReadOnlyList<int>>().Where(outOfScope.Contains)]));

        _jobs.GetBulkPriceTargetsAsync(default!).ReturnsForAnyArgs(ci =>
        {
            var current = Fixture["current"]!.AsObject();
            return Task.FromResult(ci.Arg<IReadOnlyList<int>>()
                .Where(id => current.ContainsKey(id.ToString(CultureInfo.InvariantCulture)))
                .ToDictionary(id => id, id =>
                {
                    var job = current[id.ToString(CultureInfo.InvariantCulture)]!;
                    return new BulkPriceTarget(id, (string)job["number"]!, (decimal)job["amount"]!,
                        (bool?)job["archived"] ?? false, (bool?)job["refused"] ?? false);
                }));
        });
    }

    private static PriceUploadPlanRequest FixtureRequest() => new("gross",
        [.. Fixture["rows"]!.AsArray().Select(r => new PriceUploadRow((string?)r!["jobNo"], (decimal?)r["amount"]))]);

    [Fact]
    public async Task EachRowVerdict_MatchesTheFixture()
    {
        var plan = await _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken);

        Assert.False((bool)plan["applied"]!);
        var rows = plan["rows"]!.AsArray();
        var expected = Fixture["expected"]!.AsArray();
        Assert.Equal(expected.Count, rows.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            foreach (var (key, want) in expected[i]!.AsObject())
            {
                var got = rows[i]![key];
                Assert.True(got is not null, $"row {i + 1} lacks {key}");
                if (want is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number) Assert.Equal(decimal.Parse(v.ToJsonString(), CultureInfo.InvariantCulture), decimal.Parse(got!.ToJsonString(), CultureInfo.InvariantCulture));
                else Assert.Equal(want!.ToJsonString(), got!.ToJsonString());
            }
        }
    }

    [Fact]
    public async Task SkippedRows_CarryNoAmounts()
    {
        var plan = await _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken);

        foreach (var row in plan["rows"]!.AsArray().Where(r => ((string)r!["status"]!).StartsWith("skipped:", StringComparison.Ordinal)))
        {
            Assert.Null(row!["currentAmount"]);
            Assert.Null(row["proposedAmount"]);
        }
    }

    [Fact]
    public async Task TheSummary_CountsEachVerdict_AndTheNetDifference()
    {
        var summary = (await _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken))["summary"]!;

        Assert.Equal(9, (int)summary["rows"]!);
        Assert.Equal(2, (int)summary["amountsWouldChange"]!);
        Assert.Equal(1, (int)summary["amountsUnchanged"]!);
        Assert.Equal(6, (int)summary["skipped"]!);
        Assert.Equal(2, (int)summary["skippedLocked"]!);
        Assert.Equal(2, (int)summary["skippedNotFound"]!);
        Assert.Equal(1, (int)summary["skippedNoProposal"]!);
        Assert.Equal(1, (int)summary["skippedOutOfScope"]!);
        Assert.Equal(35.5m, (decimal)summary["netAmountDifference"]!);
    }

    [Fact]
    public async Task AnOutOfScopeJob_IsNeverReadForItsAmount()
    {
        await _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken);

        await _jobs.Received(1).GetBulkPriceTargetsAsync(Arg.Is<IReadOnlyList<int>>(ids => !ids.Contains(704)));
    }

    [Theory]
    [InlineData("base")]
    [InlineData("recalculate")]
    public async Task AnyModeButGross_IsRefused_BeforeAnythingIsRead(string mode)
    {
        var e = await Assert.ThrowsAsync<AgentReadException>(() => _service.PlanAsync(new PriceUploadPlanRequest(mode, [new("KT1", 1)]), TestContext.Current.CancellationToken));

        Assert.Contains("gross", e.Message);
        await _jobs.DidNotReceiveWithAnyArgs().GetJobIdByNumberAsync(default!);
    }

    [Fact]
    public async Task ALoginThatCannotBulkUpdate_GetsNoPreview()
    {
        _permissions.CanBulkUpdatePricesAsync().Returns(false);

        await Assert.ThrowsAsync<AgentReadException>(() => _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken));
        await _jobs.DidNotReceiveWithAnyArgs().GetJobIdByNumberAsync(default!);
    }

    [Fact]
    public async Task MoreThan500Rows_AreRefused()
    {
        var rows = Enumerable.Range(0, 501).Select(i => new PriceUploadRow("KT" + i, 1)).ToList();

        var e = await Assert.ThrowsAsync<AgentReadException>(() => _service.PlanAsync(new PriceUploadPlanRequest("gross", rows), TestContext.Current.CancellationToken));

        Assert.Contains("500", e.Message);
        await _jobs.DidNotReceiveWithAnyArgs().GetJobIdByNumberAsync(default!);
    }

    [Fact]
    public async Task Exactly500Rows_AreAccepted()
    {
        var rows = Enumerable.Range(0, 500).Select(i => new PriceUploadRow("KT" + i, 1)).ToList();

        var plan = await _service.PlanAsync(new PriceUploadPlanRequest("gross", rows), TestContext.Current.CancellationToken);

        Assert.Equal(500, plan["rows"]!.AsArray().Count);
    }

    [Fact]
    public async Task NoRows_IsRefused() =>
        await Assert.ThrowsAsync<AgentReadException>(() => _service.PlanAsync(new PriceUploadPlanRequest("gross", []), TestContext.Current.CancellationToken));

    [Fact]
    public void TheService_DependsOnlyOnReadInterfaces_AndNoRatingOrCommandService()
    {
        var types = typeof(AgentPriceUploadPlanService).GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();

        Assert.Equal([typeof(IJobQueryRepository), typeof(IPricingPermissionService)], types);
        var members = typeof(AgentPriceUploadPlanService)
            .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Select(m => m.Name);
        Assert.DoesNotContain(members, n => n.Contains("Save", StringComparison.Ordinal) || n.Contains("Update", StringComparison.Ordinal) || n.Contains("Recalculate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyReadMethods_AreCalled_OnTheRepositoryAndPermissions()
    {
        await _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken);

        var names = _jobs.ReceivedCalls().Select(c => c.GetMethodInfo().Name)
            .Concat(_permissions.ReceivedCalls().Select(c => c.GetMethodInfo().Name))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(["CanBulkUpdatePricesAsync", "CanUsePricingModeAsync", "GetBulkPriceTargetsAsync", "GetJobIdByNumberAsync", "ValidateJobsAccessAsync"], names);
    }

    private static readonly HashSet<string> NoCosts = [AgentCapabilities.ToolPriceUploadPlan];

    [Fact]
    public async Task WithoutTheCostsClass_AmountsAndTheirVerdictAreLeftOut_ButSkipReasonsAndCountsStay()
    {
        var plan = await _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken);

        var shown = AgentFieldProjector.Apply(plan, NoCosts, true);

        var rows = shown["rows"]!.AsArray();
        Assert.All(rows, r =>
        {
            Assert.Null(r!["currentAmount"]);
            Assert.Null(r["proposedAmount"]);
            Assert.Null(r["amountDifference"]);
            Assert.Null(r["amountVerdict"]);
        });
        Assert.Equal(["previewed", "previewed", "skipped:not_found", "skipped:no_amount", "skipped:out_of_scope", "skipped:not_found", "previewed", "skipped:locked", "skipped:locked"], rows.Select(r => (string)r!["status"]!));
        Assert.Equal(6, (int)shown["summary"]!["skipped"]!);
        Assert.Equal(1, (int)shown["summary"]!["skippedOutOfScope"]!);
        Assert.Null(shown["summary"]!["netAmountDifference"]);
        Assert.False((bool)shown["applied"]!);
        var redacted = shown["redacted"]!.AsArray().Single(r => (string)r!["class"]! == AgentCapabilities.SeeCosts)!["members"]!.AsArray().Select(m => (string)m!).ToList();
        Assert.Contains("rows[].currentAmount", redacted);
        Assert.Contains("rows[].amountVerdict", redacted);
        Assert.Contains("summary.netAmountDifference", redacted);
    }

    [Fact]
    public async Task WithTheCostsClass_AmountsAreKept_AndTypedJobTextIsUntrusted()
    {
        var plan = await _service.PlanAsync(FixtureRequest(), TestContext.Current.CancellationToken);

        var shown = AgentFieldProjector.Apply(plan, new HashSet<string>([AgentCapabilities.ToolPriceUploadPlan, AgentCapabilities.SeeCosts]), true);

        var first = shown["rows"]![0]!;
        Assert.Equal(25.5m, (decimal)first["amountDifference"]!);
        Assert.Equal("would_change", (string)first["amountVerdict"]!);
        Assert.Equal("KT1", (string)first["untrusted_text"]!["reference"]!);
        Assert.Null(first["reference"]);
        Assert.Null(shown["redacted"]);
    }
}
