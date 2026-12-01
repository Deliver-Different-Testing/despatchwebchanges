#nullable enable
using System.Globalization;
using System.Text.Json.Nodes;
using DespatchWeb.Models;
using DespatchWeb.Models.Accessorial;
using DespatchWeb.Models.Dto;
using DespatchWeb.Reporting;

namespace DespatchWeb.Services.AgentRead;

public enum PriceExplainDepth
{
    Money,
    Lines,
    Full
}

/// <summary>Everything the explanation is built from. Anything not read at the requested depth is null or empty.</summary>
public sealed record PriceExplainInput(
    PriceExplainDepth Depth,
    int JobId,
    JobDownloadModel? Download,
    PriceDetailJob? PriceJob,
    IReadOnlyList<PricingChangeRow> History,
    IReadOnlyList<PriceChangeLogEntry> ChangeLog,
    IReadOnlyList<PriceFinding> Findings,
    JobViewModel? Detail,
    IReadOnlyList<JobAccessorialChargeDto>? Accessorials,
    bool? PriceNotRecalculatedNote);

/// <summary>
/// "Why did this job cost this much", as arithmetic a person can check. Pure: the service reads, this composes. Member names
/// follow the projector's vocabulary so each section is withheld with the data class it carries (money, charge lines and
/// accessorial charges with costs; accessorial notes with notes) and typed text sits under untrusted_text.
/// </summary>
public static partial class PriceExplainComposer
{
    private const decimal Tolerance = 0.02m;
    private const int OnSiteQualifyingMinutes = 15;

    private enum BookedMethod
    {
        NotRead,
        InsertBatch,
        Rollback,
        Unrecoverable
    }

    public static PriceExplainDepth? ParseDepth(string? depth) => string.IsNullOrWhiteSpace(depth)
        ? PriceExplainDepth.Full
        : depth.Trim().ToLowerInvariant() switch
        {
            "money" => PriceExplainDepth.Money,
            "lines" => PriceExplainDepth.Lines,
            "full" => PriceExplainDepth.Full,
            _ => null
        };

    public static JsonObject Compose(PriceExplainInput input, List<string> warnings)
    {
        var depth = input.Depth;
        var lines = depth >= PriceExplainDepth.Lines;
        var full = depth == PriceExplainDepth.Full;
        var priceJob = input.PriceJob;
        var header = priceJob?.Header;
        var download = input.Download;
        var detail = input.Detail;
        IReadOnlyList<PriceDetailLineRow> current = priceJob?.Current ?? [];

        var isArchived = download?.IsArchived;
        var amount = download?.Amount ?? header?.HeaderAmount;
        decimal? linesTotal = priceJob is null ? null : Round2(current.Sum(l => l.ChargeAmount));
        decimal? gap = amount is { } a && linesTotal is { } t ? Round2(a - t) : null;

        bool? ratedManually = header is null || isArchived == true ? null : header.RatedManually;
        if (isArchived == true)
        {
            warnings.Add("ratedManually is UNKNOWN on an archived job: false there cannot be told apart from not recorded, so it is reported as null.");
        }

        if (download is null)
        {
            warnings.Add("The job export row was not returned for this job: Fuel, Ppd, RawBaseAmount, the driver-pay columns, IsArchived and the invoice number are UNKNOWN, not zero.");
        }

        if (priceJob is not null && current.Count == 0)
        {
            warnings.Add("The job has no charge lines. That is a legitimate answer for a hand-priced job and is not proof the job has no price.");
        }

        var method = full ? BookedMethodOf(input.History) : BookedMethod.NotRead;
        var source = !full ? "not-read" : method == BookedMethod.Unrecoverable || priceJob is null ? "unrecoverable" : SourceName(priceJob.AsBookedSource);
        var handPriced = ratedManually == true || (full && priceJob is not null && (method == BookedMethod.Unrecoverable || priceJob.AsBookedSource == AsBookedSource.Manual));

        if (full && method == BookedMethod.Unrecoverable)
        {
            warnings.Add("No early charge-line inserts and no value-change rows in the price history: as-booked lines are UNRECOVERABLE for this job. The current lines are NOT presented as booked lines.");
        }

        if (method == BookedMethod.Rollback)
        {
            warnings.Add("As-booked lines were rebuilt by rolling the current lines back through the recorded value changes. That is weaker evidence than a real insert batch.");
        }

        var onSite = full && detail is not null ? OnSiteOf(detail, current) : null;
        var accessorials = lines && input.Accessorials is not null ? AccessorialsOf(input.Accessorials) : null;
        if (accessorials is not null && isArchived == true)
        {
            warnings.Add("Accessorial charges are read by job id with no archive fallback and no split-leg attribution: on an archived or split job this may be the parent's set, or nothing.");
        }

        var context = new FlagContext(input, priceJob, amount, linesTotal, gap, handPriced, isArchived, download?.RawBaseAmount, onSite, current, method);
        var result = new JsonObject
        {
            ["found"] = true,
            ["depth"] = depth.ToString().ToLowerInvariant(),
            ["job"] = JobBlock(input, header, ratedManually, handPriced, current, lines),
            ["money"] = MoneyBlock(download, header, amount, linesTotal, gap, current, input.Depth)
        };

        if (lines && priceJob is not null)
        {
            result["chargeLines"] = ChargeLinesBlock(priceJob, current);
        }

        if (accessorials is not null)
        {
            result["accessorialCharges"] = accessorials;
        }

        if (full)
        {
            result["asBookedCharges"] = AsBookedBlock(priceJob, source, method);
            result["bookedVsCurrentCharges"] = BookedVsCurrent(priceJob, current, handPriced, method, warnings);
            result["priceChangeLog"] = ChangeLogBlock(input.ChangeLog);
            if (onSite is not null) result["onSite"] = onSite.Json;
            result["omitted"] = new JsonArray(Omitted());
        }

        result["priceFlags"] = new JsonArray([.. Flags(context).Select(f => (JsonNode)JsonValue.Create(f)!)]);
        result["sources"] = new JsonArray([.. Sources(input).Select(s => (JsonNode)JsonValue.Create(s)!)]);
        result["warnings"] = new JsonArray([.. warnings.Select(w => (JsonNode)JsonValue.Create(w)!)]);
        return result;
    }

    private static string SourceName(AsBookedSource source) => source switch
    {
        AsBookedSource.NightlySp => "nightlySp",
        AsBookedSource.Manual => "manual",
        _ => "engine"
    };

    private static BookedMethod BookedMethodOf(IReadOnlyList<PricingChangeRow> history)
    {
        if (history.Any(h => h is { FieldName: "PricingBreakdown", OldValue: null, NewValue: not null } && h.NewValue.Contains(": $", StringComparison.Ordinal)))
        {
            return BookedMethod.InsertBatch;
        }

        return history.Any(h => h.FieldName.StartsWith("Pricing: ", StringComparison.Ordinal)) ? BookedMethod.Rollback : BookedMethod.Unrecoverable;
    }

    private static JsonObject Omitted() => new JsonObject
    {
        ["part"] = "wouldPriceNow",
        ["because"] = "The live recalculation preview (the engine's figure for today) was not run. It goes through the rating service, which also carries the write paths for re-rating; "
                      + "its New Zealand branch calls the external rating API and its US branch calls a stored procedure not proven free of side effects. "
                      + "This read performs no writes and makes no call it cannot prove is free of them. Use the Recalculate preview in the app for that figure."
    };

    private static IEnumerable<string> Sources(PriceExplainInput input)
    {
        yield return "job export row (money columns, IsArchived, invoice number)";
        yield return input.Depth == PriceExplainDepth.Full
            ? "price detail report rows (current charge lines, driver pay, price history audit trail)"
            : "price detail report rows (current charge lines and driver pay; price history not read)";
        if (input.Detail is not null) yield return "job detail read without marking the job as read";
        if (input.Accessorials is not null) yield return "applied accessorial charges";
        if (input.PriceNotRecalculatedNote is not null) yield return "job notes (searched for the MARS guard note only)";
    }
}
