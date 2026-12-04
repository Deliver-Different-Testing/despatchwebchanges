#nullable enable
using System.Text.Json.Nodes;
using DespatchWeb.Interfaces;

namespace DespatchWeb.Services.AgentRead;

public sealed record PriceUploadRow(string? JobNo, decimal? Amount);

public sealed record PriceUploadPlanRequest(string? PricingMode, IReadOnlyList<PriceUploadRow>? Rows);

public interface IAgentPriceUploadPlanService
{
    Task<JsonObject> PlanAsync(PriceUploadPlanRequest? request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Previews a gross-mode bulk price upload without applying it. Applies the human flow's permission and scope rules
/// (bulk-update permission, pricing-mode permission, access to every job) but only reads: job numbers resolve through the
/// job query repository and current amounts, archived jobs included, through GetBulkPriceTargetsAsync. A job the upload would refuse (locked live job, or an archived job that is locked and invoiced) is skipped:locked. Nothing here rates, recalculates or saves.
/// A row's status is previewed or skipped:*; whether its amount would change is amountVerdict, which the field projector
/// withholds from a role without the costs class (it would otherwise reveal how the proposal compares with the price).
/// </summary>
public sealed class AgentPriceUploadPlanService(
    IJobQueryRepository jobs,
    IPricingPermissionService permissions) : IAgentPriceUploadPlanService
{
    public const int MaxRows = 500;

    // The same tolerance the apply step uses to decide a price has not changed.
    private const decimal PriceEqualityTolerance = 0.0001m;

    public async Task<JsonObject> PlanAsync(PriceUploadPlanRequest? request, CancellationToken cancellationToken = default)
    {
        var rows = request?.Rows ?? [];
        if (rows.Count == 0) throw new AgentReadException("Give at least one row.");
        if (rows.Count > MaxRows) throw new AgentReadException($"At most {MaxRows} rows at once; send the rest in another call.");

        var mode = string.IsNullOrWhiteSpace(request!.PricingMode) ? "gross" : request.PricingMode.Trim().ToLowerInvariant();
        if (mode != "gross") throw new AgentReadException("Only pricingMode gross can be previewed.");

        if (!await permissions.CanBulkUpdatePricesAsync() || !await permissions.CanUsePricingModeAsync(mode))
        {
            throw new AgentReadException("This login cannot do bulk price updates, so there is nothing to preview.");
        }

        var resolved = new List<int?>(rows.Count);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            resolved.Add(string.IsNullOrWhiteSpace(row.JobNo) ? null : await jobs.GetJobIdByNumberAsync(row.JobNo.Trim()));
        }

        var ids = resolved.Where(i => i.HasValue).Select(i => i!.Value).Distinct().ToList();
        var outOfScope = ids.Count == 0 ? [] : (await permissions.ValidateJobsAccessAsync(ids)).ToHashSet();
        var visible = ids.Where(i => !outOfScope.Contains(i)).ToList();
        var current = visible.Count == 0 ? [] : await jobs.GetBulkPriceTargetsAsync(visible);

        var results = new JsonArray();
        var counts = new Dictionary<string, int>();
        decimal netChange = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var (json, status, change) = Plan(i + 1, rows[i], resolved[i], outOfScope, current);
            results.Add(json);
            counts[status] = counts.GetValueOrDefault(status) + 1;
            netChange += change;
        }

        return new JsonObject
        {
            ["applied"] = false,
            ["mode"] = mode,
            ["summary"] = new JsonObject
            {
                ["rows"] = rows.Count,
                ["amountsWouldChange"] = counts.GetValueOrDefault("would_change"),
                ["amountsUnchanged"] = counts.GetValueOrDefault("no_change"),
                ["skipped"] = counts.Where(c => c.Key.StartsWith("skipped:", StringComparison.Ordinal)).Sum(c => c.Value),
                ["skippedNotFound"] = counts.GetValueOrDefault("skipped:not_found"),
                ["skippedNoProposal"] = counts.GetValueOrDefault("skipped:no_amount"),
                ["skippedOutOfScope"] = counts.GetValueOrDefault("skipped:out_of_scope"),
                ["skippedLocked"] = counts.GetValueOrDefault("skipped:locked"),
                ["netAmountDifference"] = netChange
            },
            ["rows"] = results,
            ["caveats"] = new JsonArray("Preview only: nothing was changed. When the file is applied, the parent of a split job is re-totalled; that is not previewed.")
        };
    }

    private static (JsonObject Json, string Status, decimal Change) Plan(
        int rowNo, PriceUploadRow row, int? id, HashSet<int> outOfScope, Dictionary<int, Models.BulkPriceTarget> current)
    {
        var json = new JsonObject { ["row"] = rowNo, ["reference"] = row.JobNo };

        if (id is null) return Skip(json, "skipped:not_found");
        if (outOfScope.Contains(id.Value)) return Skip(json, "skipped:out_of_scope");

        json["jobId"] = id;
        if (!current.TryGetValue(id.Value, out var job)) return Skip(json, "skipped:not_found");

        json["jobNumber"] = job.JobNo;
        if (job.IsArchived) json["archived"] = true;
        if (job.Refused) return Skip(json, "skipped:locked");
        if (row.Amount is not { } proposed) return Skip(json, "skipped:no_amount");

        var difference = proposed - job.Amount;
        var status = Math.Abs(difference) < PriceEqualityTolerance ? "no_change" : "would_change";
        json["status"] = "previewed";
        json["amountVerdict"] = status;
        json["currentAmount"] = job.Amount;
        json["proposedAmount"] = proposed;
        json["amountDifference"] = difference;
        return (json, status, difference);
    }

    private static (JsonObject Json, string Status, decimal Change) Skip(JsonObject json, string status)
    {
        json["status"] = status;
        return (json, status, 0);
    }
}
