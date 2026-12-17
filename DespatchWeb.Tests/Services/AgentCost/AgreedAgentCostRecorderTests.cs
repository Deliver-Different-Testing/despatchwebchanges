#nullable enable
using DespatchWeb.Services.AgentCost;
using DespatchWeb.Services.Configurator;
using NSubstitute;

namespace DespatchWeb.Tests.Services.AgentCost;

public sealed class AgreedAgentCostRecorderTests
{
    private const int JobId = 500;
    private const int AgentId = 7;
    private readonly IConfiguratorQuoteRequestClient _configurator = Substitute.For<IConfiguratorQuoteRequestClient>();
    private readonly ILineCostStore _store = Substitute.For<ILineCostStore>();

    private AgreedAgentCostRecorder Recorder() => new(_configurator, _store);

    private void Configurator(int status, string? body)
    {
        _configurator.IsConfigured.Returns(true);
        _configurator.SendAsync(HttpMethod.Get, $"?jobId={JobId}", null, 1, Arg.Any<CancellationToken>())
            .Returns(new ConfiguratorResult(status, body));
    }

    private static string Legs(string legType, int agentId, decimal? price, bool chosen) =>
        $$"""{"legs":[{"legType":"{{legType}}","replies":[{"agentId":{{agentId}},"price":{{(price?.ToString() ?? "null")}},"isChosen":{{chosen.ToString().ToLowerInvariant()}}}]}]}""";

    [Theory]
    [InlineData("Pickup", "PICKUP_LEG")]
    [InlineData("Delivery", "DELIVERY_LEG")]
    public async Task A_leg_job_writes_the_chosen_price_on_its_parent_against_the_leg(string legType, string typeCode)
    {
        Configurator(200, Legs(legType, AgentId, 420.5m, true));
        _store.GetParentIdAsync(JobId, Arg.Any<CancellationToken>()).Returns(400);

        var result = await Recorder().RecordAsync(JobId, AgentId, 1, TestContext.Current.CancellationToken);

        Assert.Equal(new AgreedCostResult(AgreedCostStatus.Recorded, 420.5m, typeCode), result);
        await _store.Received(1).SetLineCostAsync(400, JobId, typeCode, 420.5m, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_job_with_no_parent_writes_a_door_to_door_price_as_the_base_line()
    {
        Configurator(200, Legs("DoorToDoor", AgentId, 300m, true));
        _store.GetParentIdAsync(JobId, Arg.Any<CancellationToken>()).Returns((int?)null);

        await Recorder().RecordAsync(JobId, AgentId, 1, TestContext.Current.CancellationToken);

        await _store.Received(1).SetLineCostAsync(JobId, null, "BASE", 300m, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(99, 100, true)]   // chosen, but for a different agent
    [InlineData(AgentId, 100, false)] // this agent replied, but was not chosen
    [InlineData(AgentId, null, true)] // chosen without a price
    public async Task Nothing_is_recorded_unless_this_agent_was_chosen_with_a_price(int agentId, int? price, bool chosen)
    {
        Configurator(200, Legs("Pickup", agentId, price, chosen));

        var result = await Recorder().RecordAsync(JobId, AgentId, 1, TestContext.Current.CancellationToken);

        Assert.Equal(AgreedCostStatus.NoAgreedPrice, result.Status);
        await _store.DidNotReceiveWithAnyArgs().SetLineCostAsync(default, default, default!, default, default);
    }

    [Theory]
    [InlineData(503)]
    [InlineData(504)]
    [InlineData(404)]
    public async Task An_unreachable_configurator_records_nothing_and_says_so(int status)
    {
        Configurator(status, null);

        var result = await Recorder().RecordAsync(JobId, AgentId, 1, TestContext.Current.CancellationToken);

        Assert.Equal(AgreedCostStatus.Unavailable, result.Status);
        await _store.DidNotReceiveWithAnyArgs().SetLineCostAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task An_unconfigured_link_is_unavailable_without_a_call()
    {
        _configurator.IsConfigured.Returns(false);

        var result = await Recorder().RecordAsync(JobId, AgentId, 1, TestContext.Current.CancellationToken);

        Assert.Equal(AgreedCostStatus.Unavailable, result.Status);
        await _configurator.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task A_garbled_reply_is_unavailable_not_a_crash()
    {
        Configurator(200, "<html>");

        var result = await Recorder().RecordAsync(JobId, AgentId, 1, TestContext.Current.CancellationToken);

        Assert.Equal(AgreedCostStatus.Unavailable, result.Status);
    }
}
