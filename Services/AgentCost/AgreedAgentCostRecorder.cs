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
    /// agent counts; anything else records nothing, so the agent's estimate is never booked in its place. When the job
    /// moves from another agent whose chosen price was booked on this leg, that cost is zeroed.
    /// </summary>
    Task<AgreedCostResult> RecordAsync(int jobId, int agentId, int actingUserId, int? previousAgentId, CancellationToken ct);
}

public interface ILineCostStore
{
    Task<int?> GetParentIdAsync(int jobId, CancellationToken ct);

    Task<bool> JobHasAgentAsync(int jobId, CancellationToken ct);

    Task<int?> GetAgentIdAsync(int jobId, CancellationToken ct);

    Task<bool> IsQuoteAsync(int jobId, CancellationToken ct);

    Task SetLineCostAsync(int parentJobId, int? childJobId, string typeCode, decimal amountExGst, CancellationToken ct);
}

public sealed class AgreedAgentCostRecorder(
    IConfiguratorQuoteRequestClient configurator,
    ILineCostStore store) : IAgreedAgentCostRecorder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AgreedCostResult> RecordAsync(int jobId, int agentId, int actingUserId, int? previousAgentId, CancellationToken ct)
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

        var ownReplies = (legs?.Legs ?? [])
            .Where(leg => leg.JobId == jobId)
            .SelectMany(leg => (leg.Replies ?? []).Select(reply => (leg, reply)))
            .Where(x => x.reply is { IsChosen: true, Price: > 0 })
            .ToList();

        var chosen = ownReplies.FirstOrDefault(x => x.reply.AgentId == agentId);
        if (chosen.leg is not null && chosen.reply.Price is { } price)
        {
            var written = await WriteAsync(jobId, chosen.leg.LegType, price, ct);
            return written is null
                ? new AgreedCostResult(AgreedCostStatus.Unavailable)
                : new AgreedCostResult(AgreedCostStatus.Recorded, price, written);
        }

        if (previousAgentId is { } previous && previous != agentId)
        {
            var stale = ownReplies.FirstOrDefault(x => x.reply.AgentId == previous);
            if (stale.leg is not null)
            {
                await WriteAsync(jobId, stale.leg.LegType, 0m, ct);
            }
        }

        return new AgreedCostResult(AgreedCostStatus.NoAgreedPrice);
    }

    private async Task<string?> WriteAsync(int jobId, string? legType, decimal amount, CancellationToken ct)
    {
        var typeCode = legType switch
        {
            "Pickup" => "PICKUP_LEG",
            "Delivery" => "DELIVERY_LEG",
            "DoorToDoor" => "BASE",
            _ => null
        };

        var parentId = await store.GetParentIdAsync(jobId, ct);
        var isLeg = parentId is { } p && p != jobId;
        if (typeCode is null || isLeg == (typeCode == "BASE"))
        {
            Log.Warning("Agreed price for job {JobId} not booked: {LegType} quote does not fit a {Shape} job",
                jobId, legType, isLeg ? "leg" : "standalone");
            return null;
        }

        await store.SetLineCostAsync(isLeg ? parentId!.Value : jobId, isLeg ? jobId : null, typeCode, amount, ct);
        return typeCode;
    }

    private sealed record LegsResponse(List<Leg>? Legs);

    private sealed record Leg(int JobId, string? LegType, List<Reply>? Replies);

    private sealed record Reply(int AgentId, decimal? Price, bool IsChosen);
}
