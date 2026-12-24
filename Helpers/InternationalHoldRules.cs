using System.Linq.Expressions;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Helpers;

/// <summary>
/// A held booking for an international service arrives with no price; it can't leave On Hold until the office has
/// priced it. Voiding is still allowed.
/// </summary>
public static class InternationalHoldRules
{
    public const int OnHoldStatusId = 100;

    public static readonly Expression<Func<TucJob, bool>> AwaitingPrice = j =>
        j.UcjbStatus == OnHoldStatusId
        && (j.UcjbAmount == null || j.UcjbAmount == 0)
        && j.UcjbSpeedNavigation.InternationalService;

    /// <summary>A voided job comes back as New, except an unpriced international one, which goes back On Hold.</summary>
    public static int RestoreStatus(bool wasVoid, decimal? amount, bool international) =>
        wasVoid && international && (amount ?? 0) == 0 ? OnHoldStatusId : (int)JobStatus.New;

    /// <summary>For writes that bypass change tracking (ExecuteUpdate, stored procedures).</summary>
    public static async Task EnsureReleasableAsync(DespatchContext db, IReadOnlyCollection<int> jobIds,
        CancellationToken cancellationToken = default)
    {
        if (await db.TucJobs.IgnoreQueryFilters()
                .Where(j => jobIds.Contains(j.UcjbId))
                .AnyAsync(AwaitingPrice, cancellationToken))
        {
            throw new InternationalPriceRequiredException();
        }
    }
}
