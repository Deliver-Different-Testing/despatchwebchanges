#nullable enable
using System.Net;
using System.Text.Json;
using DespatchWeb.Services.Configurator;
using Serilog;

namespace DespatchWeb.Services.AgentCost;

public enum AgreedCostStatus
{
    Recorded,
    NoAgreedPrice,
    Unavailable
}

public sealed record AgreedCostResult(AgreedCostStatus Status, decimal? Amount = null, string? TypeCode = null);

public interface IAgreedAgentCostRecorder
{
    /// <summary>
    /// Writes the price the dispatcher agreed with this agent as the job's leg cost. Only a price chosen for this exact
    /// agent counts; anything else records nothing, so the agent's estimate is never booked in its place.
    /// </summary>
    Task<AgreedCostResult> RecordAsync(int jobId, int agentId, int actingUserId, CancellationToken ct);
}

public interface ILineCostStore
{
    Task<int?> GetParentIdAsync(int jobId, CancellationToken ct);

    Task<bool> JobHasAgentAsync(int jobId, CancellationToken ct);

    Task SetLineCostAsync(int parentJobId, int? childJobId, string typeCode, decimal amountExGst, CancellationToken ct);
}

public sealed class AgreedAgentCostRecorder(
    IConfiguratorQuoteRequestClient configurator,
    ILineCostStore store) : IAgreedAgentCostRecorder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AgreedCostResult> RecordAsync(int jobId, int agentId, int actingUserId, CancellationToken ct)
    {
        if (!configurator.IsConfigured)
        {
            return new AgreedCostResult(AgreedCostStatus.Unavailable);
        }

        var response = await configurator.SendAsync(HttpMethod.Get, $"?jobId={jobId}", null, actingUserId, ct);
        if (response.Status != (int)HttpStatusCode.OK || response.Body is null)
        {
            Log.Warning("Agreed price for job {JobId} could not be read from the configurator (status {Status})", jobId, response.Status);
            return new AgreedCostResult(AgreedCostStatus.Unavailable);
        }

        LegsResponse? legs;
        try
        {
            legs = JsonSerializer.Deserialize<LegsResponse>(response.Body, Json);
        }
        catch (JsonException)
        {
            return new AgreedCostResult(AgreedCostStatus.Unavailable);
        }

        var match = legs?.Legs?
            .SelectMany(leg => (leg.Replies ?? []).Select(reply => (leg, reply)))
            .FirstOrDefault(x => x.reply is { IsChosen: true, Price: > 0 } && x.reply.AgentId == agentId);
        if (match is not { reply.Price: { } price } || match.Value.leg is null)
        {
            return new AgreedCostResult(AgreedCostStatus.NoAgreedPrice);
        }

        var parentId = await store.GetParentIdAsync(jobId, ct);
        var isLeg = parentId is { } p && p != jobId;
        var typeCode = match.Value.leg.LegType switch
        {
            "Pickup" => "PICKUP_LEG",
            "Delivery" => "DELIVERY_LEG",
            _ => "BASE"
        };

        await store.SetLineCostAsync(isLeg ? parentId!.Value : jobId, isLeg ? jobId : null, typeCode, price, ct);
        return new AgreedCostResult(AgreedCostStatus.Recorded, price, typeCode);
    }

    private sealed record LegsResponse(List<Leg>? Legs);

    private sealed record Leg(string? LegType, List<Reply>? Replies);

    private sealed record Reply(int AgentId, decimal? Price, bool IsChosen);
}
