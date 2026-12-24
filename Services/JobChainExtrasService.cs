using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Services;

public sealed class JobChainExtrasService(IDbContextFactory<DespatchContext> contextFactory) : IJobChainExtrasService
{
    public async Task<IReadOnlyList<ChainJobExtras>> GetAsync(int jobId, CancellationToken ct = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);

        // Family ids come from TucJobs, which carries the EF scope filters; the tables below do not.
        var root = await context.TucJobs.Where(j => j.UcjbId == jobId)
            .Select(j => j.ParentId ?? j.UcjbId).FirstOrDefaultAsync(ct);
        if (root == 0) return [];
        var ids = await context.TucJobs.Where(j => j.UcjbId == root || j.ParentId == root)
            .Select(j => j.UcjbId).ToListAsync(ct);

        var totes = await context.Database.SqlQuery<ToteRow>($"""
            SELECT i.SourceJobId AS JobId, i.LinehaulToteId AS ToteId, t.ToteBarcode AS Barcode
            FROM dbo.tblLinehaulToteItem i
            JOIN dbo.tblLinehaulTote t ON t.LinehaulToteId = i.LinehaulToteId
            WHERE i.RemovedAt IS NULL AND i.SourceJobId IN (SELECT CAST(value AS int) FROM STRING_SPLIT({string.Join(',', ids)}, ','))
            """).ToListAsync(ct);

        var automations = await context.Database.SqlQuery<AutomationRow>($"""
            SELECT JobId, RuleName, Success
            FROM dbo.AutomationExecutionLog
            WHERE ConditionsMet = 1 AND JobId IN (SELECT CAST(value AS int) FROM STRING_SPLIT({string.Join(',', ids)}, ','))
            """).ToListAsync(ct);

        var steps = await context.Database.SqlQuery<CountRow>($"""
            SELECT JobId, COUNT(*) AS Total
            FROM dbo.JobWorkflowStep
            WHERE CompletedAt IS NOT NULL AND JobId IN (SELECT CAST(value AS int) FROM STRING_SPLIT({string.Join(',', ids)}, ','))
            GROUP BY JobId
            """).ToListAsync(ct);

        var notifications = await context.TucEvents
            .Where(e => e.UcevNotificationSent && e.UcevJobId != null && ids.Contains(e.UcevJobId.Value))
            .GroupBy(e => e.UcevJobId!.Value)
            .Select(g => new CountRow { JobId = g.Key, Total = g.Count() })
            .ToListAsync(ct);

        return Combine(ids, totes, automations, steps, notifications);
    }

    internal static IReadOnlyList<ChainJobExtras> Combine(
        IEnumerable<int> ids,
        IReadOnlyList<ToteRow> totes,
        IReadOnlyList<AutomationRow> automations,
        IReadOnlyList<CountRow> steps,
        IReadOnlyList<CountRow> notifications)
    {
        var result = new List<ChainJobExtras>();
        foreach (var id in ids)
        {
            var toteRows = totes.Where(t => t.JobId == id).ToList();
            var runs = automations.Where(a => a.JobId == id).ToList();
            var stepCount = steps.FirstOrDefault(s => s.JobId == id)?.Total ?? 0;
            var sent = notifications.FirstOrDefault(n => n.JobId == id)?.Total ?? 0;
            if (toteRows.Count == 0 && runs.Count == 0 && stepCount == 0 && sent == 0) continue;

            var labels = toteRows.Select(t => t.Barcode).Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b!)
                .Distinct().OrderBy(b => b, StringComparer.Ordinal).ToList();
            result.Add(new ChainJobExtras(
                id,
                toteRows.Count == 0 ? null : new ChainToteExtras(toteRows.Select(t => t.ToteId).Distinct().Count(), toteRows.Count, labels),
                runs.Select(r => r.RuleName).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().ToList(),
                runs.Count(r => !r.Success),
                stepCount,
                sent));
        }
        return result;
    }

    internal sealed class ToteRow { public int JobId { get; set; } public int ToteId { get; set; } public string? Barcode { get; set; } }
    internal sealed class AutomationRow { public int JobId { get; set; } public string? RuleName { get; set; } public bool Success { get; set; } }
    internal sealed class CountRow { public int JobId { get; set; } public int Total { get; set; } }
}
