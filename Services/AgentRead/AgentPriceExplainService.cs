#nullable enable
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Accessorial;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Reporting;
using Serilog;

namespace DespatchWeb.Services.AgentRead;

public interface IAgentPriceExplainService
{
    Task<JsonObject> GetAsync(string? jobNumber, int? jobId, string? depth, CancellationToken cancellationToken = default);
}

/// <summary>
/// Why a job cost what it did, from read-only paths only: the export row, the price detail report rows (current lines and the
/// price history audit trail, which replaces the delivery journey endpoint because that one can write a pending web quantity
/// change), the job detail without the mark-as-read write, applied accessorial charges and the notes list. The live recalculation
/// preview is not run: see the omitted entry in the answer.
/// </summary>
public sealed partial class AgentPriceExplainService(
    IJobQueryRepository jobs,
    IAccessorialChargeService accessorials,
    INoteRepository notes,
    ITenantInfoService tenant) : IAgentPriceExplainService
{
    [GeneratedRegex(@"price not recalculated\s*-\s*no rate found", RegexOptions.IgnoreCase)]
    private static partial Regex NoRateFound();

    public async Task<JsonObject> GetAsync(string? jobNumber, int? jobId, string? depth, CancellationToken cancellationToken = default)
    {
        var parsed = PriceExplainComposer.ParseDepth(depth) ?? throw new AgentReadException("depth must be money, lines or full.");

        var id = jobId;
        if (id is null)
        {
            if (string.IsNullOrWhiteSpace(jobNumber)) throw new AgentReadException("Give either job (the job number) or job_id.");
            id = await jobs.GetJobIdByNumberAsync(jobNumber.Trim());
            if (id is null) return NotFound(jobNumber);
        }

        List<string> warnings = [];
        var download = await SafeAsync("The job export row", warnings, async () =>
            (await jobs.PodSearchDownloadAsync([], [], string.Empty, string.Empty, default, default, [], id.Value)).FirstOrDefault(r => r.Id == id.Value));

        cancellationToken.ThrowIfCancellationRequested();
        var raw = await SafeAsync("The price detail rows", warnings, () => jobs.GetPriceDetailReportAsync(
            new PriceDetailReportRequest { JobId = id, CourierIds = [], ClientIds = [], SpeedIds = [], Wild = string.Empty, Job = string.Empty }, cancellationToken));

        if (download is null && raw is not { Headers.Count: > 0 }) return NotFound(jobNumber ?? id.Value.ToString());

        var full = parsed == PriceExplainDepth.Full;
        PriceDetailReportData? data = null;
        if (raw is { Headers.Count: > 0 })
        {
            var scoped = full ? raw : new PriceDetailReportRaw { Headers = raw.Headers, CurrentLines = raw.CurrentLines, History = [] };
            data = PriceDetailReportData.From(scoped, tenant);
        }

        var detail = parsed >= PriceExplainDepth.Lines ? await ReadDetailAsync(id.Value, warnings) : null;
        var charges = parsed >= PriceExplainDepth.Lines
            ? await SafeAsync("The applied accessorial charges", warnings, () => accessorials.GetAppliedChargesAsync(id.Value))
            : null;
        var priceNote = full ? await ReadNoRateNoteAsync(id.Value, warnings) : null;

        var input = new PriceExplainInput(
            parsed, id.Value, download, data is { Jobs.Count: > 0 } ? data.Jobs[0] : null,
            full ? raw?.History ?? [] : [],
            data?.ChangeLog ?? [],
            data is null ? [] : PriceDetailFindings.Detect(data),
            detail, charges, priceNote);

        return PriceExplainComposer.Compose(input, warnings);
    }

    private async Task<JobViewModel?> ReadDetailAsync(int id, List<string> warnings)
    {
        try
        {
            return await jobs.GetJobWithoutMarkingReadAsync(id);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
        catch (Exception e)
        {
            return Unread<JobViewModel>("The job detail", e, warnings);
        }
    }

    private async Task<bool?> ReadNoRateNoteAsync(int id, List<string> warnings)
    {
        var list = await SafeAsync("The job notes", warnings, () => notes.GetNotesByJobIdAsync(id));
        return list?.Any(n => n.NoteText is { } text && NoRateFound().IsMatch(text));
    }

    private static async Task<T?> SafeAsync<T>(string label, List<string> warnings, Func<Task<T>> read) where T : class?
    {
        try
        {
            return await read();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            return Unread<T>(label, e, warnings);
        }
    }

    private static T? Unread<T>(string label, Exception e, List<string> warnings) where T : class?
    {
        Log.Warning(e, "price-explain: {Label} could not be read", label);
        warnings.Add($"{label} could not be read ({e.GetType().Name}): that part is UNKNOWN, not empty.");
        return null;
    }

    private static JsonObject NotFound(string? job) => new()
    {
        ["found"] = false,
        ["job"] = job,
        ["message"] = "No job with that number or id. Check the number (and the tenant you are connected to)."
    };
}
