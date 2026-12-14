using System.Linq.Expressions;
using DespatchWeb.EntityClasses;
using DespatchWeb.Exceptions;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Accessorial;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Repositories;

public class AccessorialChargeRepository(IDbContextFactory<DespatchContext> contextFactory)
    : BaseRepository(contextFactory), IAccessorialChargeRepository
{
    private static readonly Expression<Func<JobAccessorialCharge, JobAccessorialChargeDto>> AppliedChargeProjection =
        jac => new JobAccessorialChargeDto
        {
            JobAccessorialChargeId = jac.JobAccessorialChargeId,
            JobId = jac.JobId,
            AccessorialChargeId = jac.AccessorialChargeId,
            Name = jac.AccessorialCharge.Name,
            ChargeType = jac.AccessorialCharge.ChargeType,
            UnitTypeId = jac.AccessorialCharge.UnitTypeId,
            UnitTypeName = jac.AccessorialCharge.UnitType != null ? jac.AccessorialCharge.UnitType.Name : null,
            BaseRate = jac.AccessorialCharge.BaseRate,
            RatePerUnit = jac.AccessorialCharge.RatePerUnit,
            PercentageRate = jac.AccessorialCharge.PercentageRate,
            DriverBaseRate = jac.AccessorialCharge.DriverBaseRate,
            DriverRatePerUnit = jac.AccessorialCharge.DriverRatePerUnit,
            DriverPercentageRate = jac.AccessorialCharge.DriverPercentageRate,
            FreeAllowance = jac.AccessorialCharge.FreeAllowance,
            FreeAllowanceUnitTypeName = jac.AccessorialCharge.FreeAllowanceUnitType != null
                ? jac.AccessorialCharge.FreeAllowanceUnitType.Name
                : null,
            MinimumQuantity = jac.AccessorialCharge.MinimumQuantity,
            MinimumCharge = jac.AccessorialCharge.MinimumCharge,
            MaximumCharge = jac.AccessorialCharge.MaximumCharge,
            InputValue = jac.InputValue,
            ItemCount = jac.ItemCount,
            CalculatedAmount = jac.CalculatedAmount,
            OverrideAmount = jac.OverrideAmount,
            DriverCalculatedAmount = jac.DriverCalculatedAmount,
            DriverOverrideAmount = jac.DriverOverrideAmount,
            CalculationOrder = jac.AccessorialCharge.CalculationOrder,
            AppliedByRule = jac.AppliedByRule,
            DistanceOverMiles = jac.AccessorialCharge.DistanceOverMiles,
            DistanceUpToMiles = jac.AccessorialCharge.DistanceUpToMiles,
            Notes = jac.Notes,
            AddedAtStage = jac.AddedAtStage,
            CreatedBy = jac.CreatedBy,
            Created = jac.Created
        };

    public async Task<IReadOnlyList<AccessorialChargeDto>> GetAvailableChargesAsync(int accessorialChargeGroupId,
        int jobId) =>
        await Context.AccessorialChargeGroupMembers
            .Where(acgm => acgm.AccessorialChargeGroupId == accessorialChargeGroupId)
            .Select(acgm => acgm.AccessorialCharge)
            .Where(ac => ac.Active && ac.AvailableAtDispatch)
            .OrderBy(ac => ac.CalculationOrder)
            .Select(ac => new AccessorialChargeDto
            {
                AccessorialChargeId = ac.AccessorialChargeId,
                Name = ac.Name,
                Description = ac.Description,
                ChargeType = ac.ChargeType,
                UnitTypeId = ac.UnitTypeId,
                UnitTypeName = ac.UnitType != null ? ac.UnitType.Name : null,
                BaseRate = ac.BaseRate,
                RatePerUnit = ac.RatePerUnit,
                PercentageRate = ac.PercentageRate,
                MinimumCharge = ac.MinimumCharge,
                MaximumCharge = ac.MaximumCharge,
                MinimumQuantity = ac.MinimumQuantity,
                FreeAllowance = ac.FreeAllowance,
                FreeAllowanceUnitTypeId = ac.FreeAllowanceUnitTypeId,
                FreeAllowanceUnitTypeName = ac.FreeAllowanceUnitType != null
                    ? ac.FreeAllowanceUnitType.Name
                    : null,
                ConditionalNote = ac.ConditionalNote,
                CalculationOrder = ac.CalculationOrder,
                AlreadyApplied = ac.JobAccessorialCharges.Any(jac => jac.JobId == jobId)
            })
            .ToListAsync();

    public async Task<IReadOnlyList<JobAccessorialChargeDto>> GetAppliedChargesAsync(int jobId)
    {
        if (!await Context.IsJobVisibleAsync(jobId))
        {
            return [];
        }

        var charges = await Context.JobAccessorialCharges
            .Where(jac => jac.JobId == jobId)
            .Where(jac => !Context.CurrentIsBranchScoped || Context.TucJobs.Any(j => j.UcjbId == jac.JobId))   // branch-limited staff: visible jobs only
            .OrderBy(jac => jac.Created)
            .Select(AppliedChargeProjection)
            .ToListAsync();

        var alwaysApplyIds = await GetAlwaysApplyChargeIdsAsync(jobId);
        return [.. charges.Select(c => c with { AlwaysApply = alwaysApplyIds.Contains(c.AccessorialChargeId) })];
    }

    public async Task AddChargeAsync(int jobId, JobAccessorialChargeCreateRequest request, string userName,
        int? staffId = null)
    {
        // The stored procedure works by job id and bypasses the EF filters: branch-limited staff may only add to visible jobs.
        if (Context.CurrentIsBranchScoped && !await Context.AllJobsVisibleAsync([jobId]))
        {
            throw new JobNotFoundException("Job not found.");
        }

        var chargeName = await Context.AccessorialCharges
            .Where(c => c.AccessorialChargeId == request.AccessorialChargeId)
            .Select(c => c.Name)
            .FirstOrDefaultAsync() ?? $"Charge {request.AccessorialChargeId}";
        var added = request.InputValue is null ? "added" : PricingJourney.FormatAmount(request.InputValue);
        var newValue = $"{chargeName}: {added}";
        var reasonEntry = new AccessorialReasonEntry(jobId, "Not charged",
            newValue.Length <= 200 ? newValue : newValue[..200], request.Reason, staffId);

        await WithReasonEntryAsync(reasonEntry, async () =>
        {
            await Context.Procedures.sp_AddJobAccessorialAsync(
                jobId,
                request.AccessorialChargeId,
                request.InputValue,
                request.ItemCount,
                "dispatch",
                userName ?? "Unknown",
                request.Notes,
                new OutputParameter<decimal?>());
            return 1;
        });
    }

    // jobAccessorialCharge has no scope filter, so a scoped caller only reaches charges on jobs it can see.
    private IQueryable<JobAccessorialCharge> ChargeInScope(int jobAccessorialChargeId)
    {
        var charges = Context.JobAccessorialCharges.Where(jac => jac.JobAccessorialChargeId == jobAccessorialChargeId);
        return Context.CurrentBypassFilters
            ? charges
            : charges.Where(jac => Context.TucJobs.Any(j => j.UcjbId == jac.JobId)
                                   || Context.TucJobArchives.Any(j => j.UcjbId == jac.JobId));
    }

    public async Task<JobAccessorialChargeDto> GetAppliedChargeWithDetailsAsync(int jobAccessorialChargeId) =>
        await ChargeInScope(jobAccessorialChargeId)
            .Select(AppliedChargeProjection)
            .FirstOrDefaultAsync();

    public Task UpdateChargeAsync(int jobAccessorialChargeId, decimal calculatedAmount, decimal? overrideAmount,
        decimal? driverCalculatedAmount, decimal? driverOverrideAmount, decimal? inputValue, int itemCount, string notes,
        string userName, AccessorialReasonEntry reasonEntry = null) =>
        WithReasonEntryAsync(reasonEntry, async () =>
            await ChargeInScope(jobAccessorialChargeId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(jac => jac.InputValue, inputValue)
                    .SetProperty(jac => jac.ItemCount, itemCount)
                    .SetProperty(jac => jac.Notes, notes)
                    .SetProperty(jac => jac.CalculatedAmount, calculatedAmount)
                    .SetProperty(jac => jac.OverrideAmount, overrideAmount)
                    .SetProperty(jac => jac.DriverCalculatedAmount, driverCalculatedAmount)
                    .SetProperty(jac => jac.DriverOverrideAmount, driverOverrideAmount)
                    .SetProperty(jac => jac.LastModified, DateTime.UtcNow)
                    .SetProperty(jac => jac.LastModifiedBy, userName ?? "Unknown")));

    public async Task DeleteChargeAsync(int jobAccessorialChargeId, AccessorialReasonEntry reasonEntry = null,
        string userName = null)
    {
        var ruleCharge = await ChargeInScope(jobAccessorialChargeId)
            .Where(jac => jac.AppliedByRule)
            .Select(jac => new { jac.JobId, jac.AccessorialChargeId })
            .FirstOrDefaultAsync();

        await WithReasonEntryAsync(reasonEntry, async () =>
        {
            var rowsDeleted = await ChargeInScope(jobAccessorialChargeId).ExecuteDeleteAsync();
            if (rowsDeleted > 0 && ruleCharge is not null)
            {
                foreach (var stale in Context.ChangeTracker.Entries<JobAccessorialChargeSuppression>()
                             .Where(e => e.State == EntityState.Added).ToList())
                {
                    stale.State = EntityState.Detached;
                }

                var alreadySuppressed = await Context.JobAccessorialChargeSuppressions.AnyAsync(s =>
                    s.JobId == ruleCharge.JobId && s.AccessorialChargeId == ruleCharge.AccessorialChargeId);
                if (!alreadySuppressed)
                {
                    Context.JobAccessorialChargeSuppressions.Add(new JobAccessorialChargeSuppression
                    {
                        JobId = ruleCharge.JobId,
                        AccessorialChargeId = ruleCharge.AccessorialChargeId,
                        SuppressedByUtc = DateTime.UtcNow,
                        SuppressedBy = userName,
                        Reason = reasonEntry?.Reason
                    });
                    await Context.SaveChangesAsync();
                }
            }

            return rowsDeleted;
        });
    }

    public async Task ApplyDistanceRulesAsync(int jobId, string userName, bool clearSuppressions = false)
    {
        if (Context.CurrentIsBranchScoped && !await Context.AllJobsVisibleAsync([jobId]))
        {
            throw new JobNotFoundException("Job not found.");
        }

        var ratedManually = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => (bool?)j.RatedManually)
            .FirstOrDefaultAsync();
        if (ratedManually is null or true)
        {
            return;
        }

        var strategy = Context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();
            if (clearSuppressions)
            {
                await Context.JobAccessorialChargeSuppressions.Where(s => s.JobId == jobId).ExecuteDeleteAsync();
            }

            await Context.Database.ExecuteSqlInterpolatedAsync(
                $"EXEC dbo.DD_stpJob_ApplyDistanceAccessorials @JobId = {jobId}, @UserName = {userName ?? "System"}");
            await transaction.CommitAsync();
        });
    }

    private async Task WithReasonEntryAsync(AccessorialReasonEntry entry, Func<Task<int>> change)
    {
        if (entry is null)
        {
            await change();
            return;
        }

        var strategy = Context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();
            var rowsChanged = await change();
            if (rowsChanged > 0)
            {
                var archived = !await Context.TucJobs.AnyAsync(j => j.UcjbId == entry.JobId);
                PricingJourney.Stage(Context, entry.StaffId, entry.JobId, archived, PricingJourney.ReasonFieldName,
                    entry.OldValue, entry.NewValue, entry.Reason);
                await Context.SaveChangesAsync();
            }

            await transaction.CommitAsync();
        });
    }

    public async Task<decimal> GetJobAmountAsync(int jobId) =>
        await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => j.UcjbAmount ?? 0m)
            .FirstOrDefaultAsync();

    public async Task<IReadOnlyList<PortionJobInfoDto>> GetPortionJobsAsync(int parentJobId)
    {
        var labels = new[] { "Pickup", "Flight", "Delivery" };
        var children = await Context.TucJobs
            .Where(j => j.ParentId == parentJobId)
            .OrderBy(j => j.UcjbId)
            .Select(j => new { j.UcjbId, j.AccessorialChargeGroupId })
            .ToListAsync();

        return
        [
            .. children
                .Select((j, i) => new PortionJobInfoDto
                {
                    JobId = j.UcjbId,
                    Label = i < labels.Length ? labels[i] : $"Portion {i + 1}",
                    AccessorialChargeGroupId = j.AccessorialChargeGroupId
                })
        ];
    }

    public async Task<decimal> GetDistanceRulePreviewAdjustmentAsync(int jobId)
    {
        // Mirrors DD_stpJob_ApplyDistanceAccessorials: same eligibility function, same skips (suppressed, manually rated,
        // overridden rows), so the preview moves by exactly what a save would add or remove.
        var adjustment = await Context.Database.SqlQuery<decimal>($"""
            SELECT CAST(
                ISNULL((SELECT SUM(f.Amount + f.FuelAmount)
                        FROM dbo.DD_fncDistanceAccessorials(j.AccessorialChargeGroupId, j.TotalDistance, j.ucjbClientID, j.ucjbDate, j.ucjbSize) f
                        WHERE NOT EXISTS (SELECT 1 FROM dbo.JobAccessorialCharges jac
                                          WHERE jac.JobId = j.ucjbID AND jac.AccessorialChargeId = f.AccessorialChargeId)
                          AND NOT EXISTS (SELECT 1 FROM dbo.JobAccessorialChargeSuppression s
                                          WHERE s.JobId = j.ucjbID AND s.AccessorialChargeId = f.AccessorialChargeId)), 0)
                - ISNULL((SELECT SUM(jac.CalculatedAmount)
                          FROM dbo.JobAccessorialCharges jac
                          WHERE jac.JobId = j.ucjbID
                            AND jac.AppliedByRule = 1
                            AND jac.OverrideAmount IS NULL
                            AND jac.DriverOverrideAmount IS NULL
                            AND NOT EXISTS (SELECT 1
                                            FROM dbo.DD_fncDistanceAccessorials(j.AccessorialChargeGroupId, j.TotalDistance, j.ucjbClientID, j.ucjbDate, j.ucjbSize) f
                                            WHERE f.AccessorialChargeId = jac.AccessorialChargeId)), 0)
                AS decimal(18, 2)) AS [Value]
            FROM dbo.tucJob j
            WHERE j.ucjbID = {jobId}
              AND j.AccessorialChargeGroupId IS NOT NULL
              AND j.TotalDistance IS NOT NULL
              AND j.RatedManually = 0
              AND NOT EXISTS (SELECT 1 FROM dbo.tucJob p WHERE p.ParentId = j.ucjbID)
            """).FirstOrDefaultAsync();
        return adjustment;
    }

    public async Task<decimal> GetTotalAppliedChargesAsync(int jobId)
    {
        var portions = await GetPortionJobsAsync(jobId);
        if (portions.Count > 0)
        {
            decimal total = 0;
            foreach (var portion in portions)
            {
                var portionCharges = await GetAppliedChargesAsync(portion.JobId);
                total += portionCharges.Sum(c => c.OverrideAmount ?? c.CalculatedAmount ?? 0m);
            }

            return total;
        }

        var charges = await GetAppliedChargesAsync(jobId);
        return charges.Sum(c => c.OverrideAmount ?? c.CalculatedAmount ?? 0m);
    }

    private async Task<HashSet<int>> GetAlwaysApplyChargeIdsAsync(int jobId)
    {
        var groupId = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => j.AccessorialChargeGroupId)
            .FirstOrDefaultAsync();

        if (groupId == null)
        {
            return [];
        }

        return
        [
            .. await Context.AccessorialChargeGroupMembers
                .Where(m => m.AccessorialChargeGroupId == groupId.Value && m.AlwaysApply)
                .Select(m => m.AccessorialChargeId)
                .ToListAsync()
        ];
    }
}