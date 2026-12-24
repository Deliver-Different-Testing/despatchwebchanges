#nullable enable
using DespatchWeb.Enums;
using DespatchWeb.Exceptions;
using DespatchWeb.Helpers;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.EntityClasses;

// Guards every tracked write that takes a job off On Hold. ExecuteUpdate and stored procedure paths don't pass through
// here and call InternationalHoldRules.EnsureReleasableAsync themselves.
public partial class DespatchContext
{
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        var speedIds = UnpricedSpeedsLeavingHold();
        if (speedIds.Count > 0 && await InternationalSpeeds(speedIds).AnyAsync(cancellationToken))
        {
            throw new InternationalPriceRequiredException();
        }

        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var speedIds = UnpricedSpeedsLeavingHold();
        if (speedIds.Count > 0 && InternationalSpeeds(speedIds).Any())
        {
            throw new InternationalPriceRequiredException();
        }

        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private List<int> UnpricedSpeedsLeavingHold() =>
        ChangeTracker.Entries<TucJob>()
            .Where(e => e.State == EntityState.Modified
                        && e.Property(j => j.UcjbStatus).OriginalValue == InternationalHoldRules.OnHoldStatusId
                        && e.Entity.UcjbStatus != InternationalHoldRules.OnHoldStatusId
                        && e.Entity.UcjbStatus != (int)JobStatus.Void
                        && !e.Entity.UcjbVoid
                        && (e.Entity.UcjbAmount ?? 0) == 0
                        && e.Entity.UcjbSpeed != null)
            .Select(e => e.Entity.UcjbSpeed!.Value)
            .ToList();

    private IQueryable<TucJobType> InternationalSpeeds(List<int> speedIds) =>
        TucJobTypes.IgnoreQueryFilters().Where(t => speedIds.Contains(t.UcjtId) && t.InternationalService);
}
