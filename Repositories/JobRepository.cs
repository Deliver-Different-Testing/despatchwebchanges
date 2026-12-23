using System.Globalization;
using System.Linq.Expressions;
using DespatchWeb.Constants;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Exceptions;
using DespatchWeb.Extensions;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Models.Response;
using DespatchWeb.Services;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Serilog;
using TimeZone = DespatchWeb.EntityClasses.TimeZone;

namespace DespatchWeb.Repositories;

public partial class JobRepository(
    IDbContextFactory<DespatchContext> contextFactory,
    ITenantInfoService infoService,
    ITenantClock clock,
    IClearListEnvelopeService clearListEnvelopeService,
    ICreateJobService createJobService,
    ICourierRepository courierRepository,
    ISuburbResolver suburbResolver)
    : BaseJobRepository(contextFactory, infoService, clock, clearListEnvelopeService), IJobQueryRepository,
        IJobCommandRepository
{
    private const decimal PriceEqualityTolerance = 0.0001m;

    /// <summary>Dispatcher id that marks a multi-leg job whose siblings share a dispatcher.</summary>
    private const int MultiLegDispatcherId = 148;

    /// <summary>
    /// Stateless — no constructor dependencies to inject, so a single shared instance avoids
    /// widening JobRepository's constructor (and every test file that builds one) for this alone.
    /// </summary>
    private static readonly PricingBreakdownAllocationService PricingBreakdownAllocation = new();

    /// <summary>Parent relationship types whose children's shared dispatcher is cleared on restore.</summary>
    private static readonly int[] SharedDispatcherRelationshipTypes = [5, 7];

    /// <summary>
    /// An archived job is invoiced when it's on a real invoice — <c>ucjbInvoiceNo</c> points at an
    /// existing <c>tucInvoiceNo</c> row (legacy rows carry 0 or a number with no invoice behind it) —
    /// or its invoice run is finished. The one definition every archived-edit lock uses.
    /// </summary>
    private static readonly Expression<Func<TucJobArchive, bool>> IsArchivedJobInvoiced =
        j => (j.UcjbInvoiceNo > 0 && j.Invoice != null) || (j.InvoiceProcess != null && j.InvoiceProcess.UcipDone);

    private static readonly int[] PodParentRelationshipTypes = [2, 8, 12];

    private readonly ITenantClock _clock = clock;
    private readonly IDbContextFactory<DespatchContext> _contextFactory = contextFactory;
    private readonly ITenantInfoService _infoService = infoService;
    private const string BulkPriceUploadReason = "Bulk price upload";

    /// <summary>
    /// Updates pricing fields (amount, PPD, fuel, courier payment) for multiple jobs manually.
    /// Handles both active and archived jobs, updates parent job totals, and manages pricing breakdowns.
    /// </summary>
    /// <param name="data">List of job pricing updates to apply.</param>
    /// <returns>The set of job IDs that were actually found and updated.</returns>
    public async Task<IReadOnlySet<int>> UpdateManualPriceAsync(IReadOnlyList<JobManualPriceModel> data)
    {
        data =
        [
            .. data.Select(item => new JobManualPriceModel
            {
                Id = item.Id,
                Amount = item.Amount ?? 0,
                RawBaseAmount = item.RawBaseAmount,
                Fuel = item.Fuel ?? 0,
                Ppd = item.Ppd ?? 0,
                CourierPayment = item.CourierPayment ?? 0,
                CourierFuel = item.CourierFuel ?? 0,
                CourierBonus = item.CourierBonus ?? 0,
                StatusName = item.StatusName,
                CourierCode = item.CourierCode,
                Void = item.Void
            })
        ];

        if (
            data.Any(d =>
                d.Id <= 0
                || (
                    d.Amount > 0
                    && (
                        d.Ppd < 0
                        || d.Fuel < 0
                        || d.CourierPayment < 0
                        || d.CourierFuel < 0
                        || d.CourierBonus < 0
                        || d.Amount < d.Ppd + d.Fuel
                        || d.Amount < d.CourierPayment + d.CourierFuel + d.CourierBonus
                    )
                )
                || (
                    d.Amount < 0
                    && (
                        d.Ppd > 0
                        || d.Fuel > 0
                        || d.CourierPayment > 0
                        || d.CourierFuel > 0
                        || d.CourierBonus > 0
                        || d.Amount > d.Ppd + d.Fuel
                        || d.Amount > d.CourierPayment + d.CourierFuel + d.CourierBonus
                    )
                )
            )
        )
        {
            throw new ArgumentException(
                "Invalid Values. Please check whether the Total is less than all other amounts", nameof(data));
        }

        var jobIds = data.Select(j => j.Id).Distinct().ToList();

        if (jobIds.Count == 0)
        {
            return new HashSet<int>();
        }

        var activeIdData = Context.TucJobs
            .Where(j =>
                jobIds.Contains(j.UcjbId)
                || (j.ParentId.HasValue && jobIds.Contains(j.ParentId.Value)))
            .Select(j => new { JobId = j.UcjbId, ParentId = j.ParentId ?? j.UcjbId });

        var archivedIdData = Context.TucJobArchives
            .Where(j =>
                jobIds.Contains(j.UcjbId)
                || (j.ParentId.HasValue && jobIds.Contains(j.ParentId.Value)))
            .Select(j => new { JobId = j.UcjbId, ParentId = j.ParentId ?? j.UcjbId });

        var idData = await activeIdData.Concat(archivedIdData).ToListAsync();

        var ids = idData
            .Select(j => j.JobId)
            .Concat(idData.Select(j => j.ParentId))
            .Distinct()
            .ToList();

        var dbData = await Context
            .TucJobs.AsTracking().Where(j =>
                (ids.Contains(j.UcjbId) || (j.ParentId.HasValue && ids.Contains(j.ParentId.Value)))
                && j.UcjbLocked != true
            )
            .ToListAsync();

        var dbDataArchive = await Context
            .TucJobArchives.AsTracking().Where(j =>
                (ids.Contains(j.UcjbId) || (j.ParentId.HasValue && ids.Contains(j.ParentId.Value)))
                && (j.UcjbLocked != 1 || !j.UcjbInvoiceNo.HasValue)
            )
            .ToListAsync();

        var dbDataDict = dbData.ToDictionary(j => j.UcjbId);
        var dbDataArchiveDict = dbDataArchive.ToDictionary(j => j.UcjbId);

        await UpdateJobStatusesAsync(data, dbDataDict, dbDataArchiveDict);

        await UpdateJobCouriersAsync(data, dbDataDict, dbDataArchiveDict);

        Log.Information("Processing {DbDataCount} active jobs and {Count} archived jobs", dbData.Count,
            dbDataArchive.Count);
        var jobsWithChangedPrices = new HashSet<int>();
        var processedJobIds = new HashSet<int>();

        foreach (var d in data)
        {
            dynamic match = dbDataDict.TryGetValue(d.Id, out var activeJob) ? activeJob
                : dbDataArchiveDict.TryGetValue(d.Id, out var archivedJob) ? archivedJob
                : null;

            if (match == null)
            {
                Log.Warning("Job with ID {DId} not found in database", d.Id);
                continue;
            }

            try
            {
                if (d.Amount.HasValue && d.Ppd.HasValue && d.Fuel.HasValue && d.CourierPayment.HasValue &&
                    d.CourierFuel.HasValue && d.CourierBonus.HasValue)
                {
                    bool priceChanged =
                        Math.Abs((match.UcjbAmount ?? 0m) - d.Amount.Value) >= PriceEqualityTolerance ||
                        Math.Abs((match.FuelSurchargeAmount ?? 0m) - d.Fuel.Value) >= PriceEqualityTolerance ||
                        Math.Abs((match.PpdexclusiveAmount ?? 0m) - d.Ppd.Value) >= PriceEqualityTolerance;

                    if (priceChanged)
                    {
                        var amountBeforeUpload = (decimal?)match.UcjbAmount;
                        match.UcjbAmount = Math.Round(d.Amount.Value, 4, MidpointRounding.AwayFromZero);
                        match.FuelSurchargeAmount = Math.Round(d.Fuel.Value, 4, MidpointRounding.AwayFromZero);
                        match.PpdexclusiveAmount = Math.Round(d.Ppd.Value, 4, MidpointRounding.AwayFromZero);
                        match.RawBaseAmount = match.UcjbAmount - match.FuelSurchargeAmount - match.PpdexclusiveAmount;
                        match.RatedManually = true;
                        jobsWithChangedPrices.Add(d.Id);
                        StagePricingJourneyRow(d.Id, !dbDataDict.ContainsKey(d.Id), "PricingChangeReason",
                            FormatAmountJourneyValue(amountBeforeUpload),
                            FormatAmountJourneyValue((decimal?)match.UcjbAmount), BulkPriceUploadReason);
                        Log.Information("Job {DId} has price change - updating", d.Id);
                    }
                    else
                    {
                        Log.Information("Job {DId} price unchanged - skipping pricing breakdown update", d.Id);
                    }
                }

                match.CourierPercentage = null;
                if (d.CourierPayment != null)
                {
                    match.CourierPayment = Math.Round(d.CourierPayment.Value, 4, MidpointRounding.AwayFromZero);
                }

                match.CourierFuel = Math.Round(d.CourierFuel.Value, 4, MidpointRounding.AwayFromZero);
                match.CourierBonus = Math.Round(d.CourierBonus.Value, 4, MidpointRounding.AwayFromZero);

                processedJobIds.Add(d.Id);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error updating job {DId}:", d.Id);
            }
        }

        var parentJobs = dbData
            .Select(j => new
            {
                j.UcjbId,
                ParentId = j.ParentId ?? j.UcjbId,
                UcjbAmount = j.UcjbAmount ?? 0m,
                j.FuelSurchargeAmount,
                PpdexclusiveAmount = j.PpdexclusiveAmount ?? 0m
            })
            .Concat(
                dbDataArchive.Select(j => new
                {
                    j.UcjbId,
                    ParentId = j.ParentId ?? j.UcjbId,
                    UcjbAmount = j.UcjbAmount ?? 0m,
                    j.FuelSurchargeAmount,
                    PpdexclusiveAmount = j.PpdexclusiveAmount ?? 0m
                })
            )
            .GroupBy(j => j.ParentId)
            .Where(x => x.Count() > 1)
            .ToList();

        foreach (var x in parentJobs)
        {
            try
            {
                dynamic parentJob = dbDataDict.TryGetValue(x.Key, out var activeParent)
                    ? activeParent
                    : dbDataArchiveDict[x.Key];

                var childJobs = x.Where(j => j.UcjbId != parentJob.UcjbId).ToList();

                if (childJobs.Count == 0)
                {
                    continue;
                }

                var totalAmount = childJobs.Sum(j => j.UcjbAmount);
                var totalFuel = childJobs.Sum(j => j.FuelSurchargeAmount);
                var totalPpd = childJobs.Sum(j => j.PpdexclusiveAmount);

                var parentPriceChanged =
                    Math.Abs((decimal)(parentJob.UcjbAmount ?? 0m) - totalAmount) >= PriceEqualityTolerance ||
                    Math.Abs((decimal)(parentJob.FuelSurchargeAmount ?? 0m) - totalFuel) >= PriceEqualityTolerance ||
                    Math.Abs((decimal)(parentJob.PpdexclusiveAmount ?? 0m) - totalPpd) >= PriceEqualityTolerance;

                if (parentPriceChanged)
                {
                    var parentAmountBefore = (decimal?)parentJob.UcjbAmount;
                    parentJob.UcjbAmount = totalAmount;
                    parentJob.FuelSurchargeAmount = totalFuel;
                    parentJob.PpdexclusiveAmount = totalPpd;
                    parentJob.RawBaseAmount = totalAmount - totalFuel - totalPpd;

                    parentJob.RatedManually = true;

                    jobsWithChangedPrices.Add(x.Key);
                    StagePricingJourneyRow(x.Key, !dbDataDict.ContainsKey(x.Key), "PricingChangeReason",
                        FormatAmountJourneyValue(parentAmountBefore), FormatAmountJourneyValue(totalAmount),
                        BulkPriceUploadReason);
                    Log.Information("Parent job {XKey} has price change - updating", x.Key);
                }
                else
                {
                    Log.Information("Parent job {XKey} price unchanged - skipping pricing breakdown update", x.Key);
                }

                processedJobIds.Add(x.Key);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error processing parent job {XKey}:", x.Key);
            }
        }

        if (jobsWithChangedPrices.Count != 0)
        {
            var activeJobIds = jobsWithChangedPrices.Where(id => dbData.Any(j => j.UcjbId == id)).ToList();
            var archivedJobIds = jobsWithChangedPrices
                .Where(id => dbDataArchive.Any(j => j.UcjbId == id) && dbData.All(j => j.UcjbId != id)).ToList();

            if (activeJobIds.Count != 0)
            {
                var existingBreakdowns = await Context.PricingBreakdowns
                    .Where(pb =>
                        activeJobIds.Contains(pb.JobId ?? 0) ||
                        activeJobIds.Contains(pb.PrebookJobId ?? 0))
                    .ToListAsync();

                if (existingBreakdowns.Count != 0)
                {
                    Log.Information(
                        "Removing {ExistingBreakdownsCount} existing pricing breakdowns for {Count} active jobs with changed prices",
                        existingBreakdowns.Count, activeJobIds.Count);
                    Context.PricingBreakdowns.RemoveRange(existingBreakdowns);
                }

                foreach (var jobId in activeJobIds)
                {
                    var jobFromDb = dbData.FirstOrDefault(j => j.UcjbId == jobId);
                    if (jobFromDb == null)
                    {
                        continue;
                    }

                    var newBreakdown = new PricingBreakdown
                    {
                        JobId = jobId,
                        PrebookJobId = null,
                        ChildJobId = jobFromDb.ParentId,
                        ChargeName = "Manually Rated",
                        ChargeAmount = jobFromDb.UcjbAmount ?? 0,
                        Total = null,
                        Included = null,
                        Charged = null,
                        PricingBreakdownTypeId = PricingBreakdownTypes.Manual
                    };

                    await Context.PricingBreakdowns.AddAsync(newBreakdown);
                    Log.Information("Added new pricing breakdown for active job {JobId} with amount {Amount}", jobId,
                        jobFromDb.UcjbAmount ?? 0);
                }
            }

            if (archivedJobIds.Count != 0)
            {
                var existingArchiveBreakdowns = await Context.PricingBreakdownArchives
                    .Where(pb =>
                        archivedJobIds.Contains(pb.JobId ?? 0) ||
                        archivedJobIds.Contains(pb.PrebookJobId ?? 0))
                    .ToListAsync();

                if (existingArchiveBreakdowns.Count != 0)
                {
                    Log.Information(
                        "Removing {ExistingBreakdownsCount} existing pricing breakdown archives for {Count} archived jobs with changed prices",
                        existingArchiveBreakdowns.Count, archivedJobIds.Count);
                    Context.PricingBreakdownArchives.RemoveRange(existingArchiveBreakdowns);
                }

                foreach (var jobId in archivedJobIds)
                {
                    var jobFromArchive = dbDataArchive.FirstOrDefault(j => j.UcjbId == jobId);
                    if (jobFromArchive == null)
                    {
                        continue;
                    }

                    var newArchiveBreakdown = new PricingBreakdownArchive
                    {
                        JobId = jobId,
                        PrebookJobId = null,
                        ChargeName = "Manually Rated",
                        ChargeAmount = jobFromArchive.UcjbAmount ?? 0,
                        PricingBreakdownTypeId = PricingBreakdownTypes.Manual,
                        Total = null,
                        Included = null,
                        Charged = null
                    };

                    await Context.PricingBreakdownArchives.AddAsync(newArchiveBreakdown);
                    Log.Information("Added new pricing breakdown archive for archived job {JobId} with amount {Amount}",
                        jobId, jobFromArchive.UcjbAmount ?? 0);
                }
            }
        }
        else
        {
            Log.Information("No jobs with changed prices - skipping pricing breakdown updates");
        }

        foreach (var d in dbData.Where(j => processedJobIds.Contains(j.UcjbId)))
        {
            d.UcjbLocked = true;
        }

        foreach (var d in dbDataArchive.Where(j => processedJobIds.Contains(j.UcjbId)))
        {
            d.UcjbLocked = 1;
        }

        var strategy = Context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();
            try
            {
                var changesCount = await Context.SaveChangesAsync();
                await transaction.CommitAsync();
                Log.Information("Successfully saved {ChangesCount} changes", changesCount);
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync();
                Log.Error(ex, "Error saving changes:");
                if (ex.InnerException != null)
                {
                    Log.Error(ex.InnerException, "Inner exception:");
                }

                throw;
            }
        });

        processedJobIds.IntersectWith(jobIds);
        return processedJobIds;
    }

    /// <summary>
    /// Updates the void status for multiple jobs. Sets UcjbVoid = true and UcjbStatus = 1000.
    /// </summary>
    /// <param name="jobIds">List of job IDs to void.</param>
    public async Task UpdateJobVoidStatusAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds.Count == 0)
        {
            return;
        }

        await using var activeContext = CreateNewContext();
        await using var archiveContext = CreateNewContext();

        var activeTask = activeContext.TucJobs
            .Where(j => jobIds.Contains(j.UcjbId))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.UcjbVoid, true)
                .SetProperty(j => j.UcjbStatus, 1000));

        var archiveTask = archiveContext.TucJobArchives
            .Where(j => jobIds.Contains(j.UcjbId))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.UcjbVoid, true)
                .SetProperty(j => j.UcjbStatus, 1000));

        await Task.WhenAll(activeTask, archiveTask);

        foreach (var jobId in jobIds)
        {
            Log.Information("Job {JobId} marked as voided via bulk upload", jobId);
        }
    }

    /// <summary>
    /// Moves job 1's POD onto job 2 (job 1 reverts to Accepted if dispatched, else New). When job 2
    /// is also done the two PODs are exchanged and statuses travel with them.
    /// </summary>
    public async Task SwapPodStateAsync(int jobId1, int jobId2)
    {
        if (jobId1 == jobId2)
        {
            throw new SwapPodException("A job's POD cannot be swapped with itself.");
        }

        var jobs = await Context.TucJobs
            .AsTracking()
            .Where(j => j.UcjbId == jobId1 || j.UcjbId == jobId2)
            .ToListAsync();
        var a = jobs.FirstOrDefault(j => j.UcjbId == jobId1);
        var b = jobs.FirstOrDefault(j => j.UcjbId == jobId2);
        if (a == null || b == null)
        {
            throw new SwapPodException("Both jobs must be live (not archived) to swap a POD.");
        }

        if (a.UcjbVoid || b.UcjbVoid)
        {
            throw new SwapPodException("A voided job cannot take part in a POD swap.");
        }

        if (!a.UcjbJobDone)
        {
            throw new SwapPodException($"Job {a.UcjbNumber} has no POD to swap.");
        }

        var aPod = CapturePod(a);
        var bPod = CapturePod(b);
        var twoSided = b.UcjbJobDone;

        var cleared = new PodState(false, null, null, null, null, null, null,
            a.UcjbCourierId != null ? (int)JobStatus.Accepted : (int)JobStatus.New);

        ApplyPod(b, twoSided ? aPod : aPod with { Status = (int)JobStatus.Completed });
        ApplyPod(a, twoSided ? bPod : cleared);

        var legsWithParent = jobs
            .Where(j => j.ParentId != null && j.ParentId != j.UcjbId && j.UcjbNumber != null &&
                        j.UcjbNumber.EndsWith('2'))
            .ToList();
        if (legsWithParent.Count > 0)
        {
            var parentIds = legsWithParent.Select(j => j.ParentId!.Value).Distinct().ToList();
            var parents = await Context.TucJobs
                .AsTracking()
                .Where(p => parentIds.Contains(p.UcjbId) && p.JobRelationshipTypeId != null &&
                            ((IEnumerable<int>)PodParentRelationshipTypes).Contains(p.JobRelationshipTypeId.Value))
                .ToListAsync();
            foreach (var leg in legsWithParent)
            {
                var parent = parents.FirstOrDefault(p => p.UcjbId == leg.ParentId);
                if (parent != null)
                {
                    ApplyPod(parent, CapturePod(leg));
                }
            }
        }

        var staffId = _infoService.GetStaffIdOrNull();
        var updatedAt = DateTime.UtcNow;
        foreach (var (job, other) in new[] { (a, b), (b, a) })
        {
            Context.JobDeliveryJourneys.Add(new JobDeliveryJourney
            {
                JobId = job.UcjbId,
                ChangeType = nameof(DeliveryJourneyChangeType.JobUpdate),
                FieldName = "PodSwap",
                OldValue = job.UcjbNumber,
                NewValue = other.UcjbNumber,
                Comments = $"POD swapped with {other.UcjbNumber}",
                StaffId = staffId,
                UpdatedAt = updatedAt,
                UpdatedByType = DeliveryJourneyUpdatedBy.TypeForStaffId(staffId)
            });
        }

        await Context.SaveChangesAsync();
    }

    /// <summary>
    /// Restores selected jobs back to dispatch status.
    /// </summary>
    /// <param name="jobIds">List of job IDs to redispatch.</param>
    public async Task ReDispatchSelectedJobsAsync(IReadOnlyList<int> jobIds)
    {
        try
        {
            await RestoreJobsCoreAsync(jobIds);
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(ReDispatchSelectedJobsAsync)));
            throw;
        }
    }

    /// <summary>
    /// Re-sends selected jobs to the courier device.
    /// </summary>
    /// <param name="jobIds">List of job IDs to resend.</param>
    public async Task ReSendSelectedJobsAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds.Count == 0)
        {
            return;
        }

        await EnsureJobsVisibleAsync(jobIds);
        await InternationalHoldRules.EnsureReleasableAsync(Context, jobIds);

        foreach (var jobId in jobIds)
        {
            await Context.Procedures.uspReDespatchJobAsync(jobId);
        }
    }

    /// <summary>
    /// Re-assigns selected jobs to auto-dispatch for courier reassignment.
    /// </summary>
    /// <param name="jobIds">List of job IDs to reassign.</param>
    public async Task ReAssignSelectedJobsAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds.Count == 0)
        {
            return;
        }

        await EnsureJobsVisibleAsync(jobIds);
        await InternationalHoldRules.EnsureReleasableAsync(Context, jobIds);

        foreach (var jobId in jobIds)
        {
            await Context.Procedures.uspReassignJobAsync(jobId);
        }
    }

    /// <summary>
    /// Sets a job as the first priority job for a courier.
    /// </summary>
    public async Task SetFirstJobAsync(int jobId, int courierId)
    {
        await EnsureJobsVisibleAsync([jobId]);
        await EnsureCourierVisibleAsync(courierId);
        if (await AllocationRules.RefusalAsync(Context, [jobId], courierId) is { } refusal)
        {
            throw new AllocationRefusedException(refusal);
        }

        await InternationalHoldRules.EnsureReleasableAsync(Context, [jobId]);
        await Context.Procedures.DES_stpJob_AutoDespatchSelectedJobs_FSCourierIDAsync(jobId, courierId);
    }

    // Branches (B2): these actions run stored procedures by id, so the EF filters never see them. A branch-limited
    // caller may only act on jobs and couriers the filters let them see; everyone else is unaffected.
    private async Task EnsureJobsVisibleAsync(IReadOnlyCollection<int> jobIds)
    {
        if (!await Context.AllJobsVisibleAsync(jobIds))
        {
            throw new JobNotFoundException("One or more of the jobs were not found.");
        }
    }

    private async Task EnsureCourierVisibleAsync(int courierId)
    {
        if (!await Context.CourierVisibleAsync(courierId))
        {
            throw new JobNotFoundException("The courier was not found.");
        }
    }

    public async Task<bool> IsJobHiddenByBranchScopeAsync(int jobId) =>
        Context.CurrentIsBranchScoped && !await Context.AllJobsVisibleAsync([jobId]);

    public async Task<bool> IsJobMediaKeyHiddenByBranchScopeAsync(string key) =>
        Context.CurrentIsBranchScoped
        && (!JobMediaKey.TryGetJobId(key, out var keyJobId) || !await Context.AllJobsVisibleAsync([keyJobId]));

    /// <summary>
    /// Updates POD (proof of delivery) details including name, time, and status for a job and its related jobs.
    /// </summary>
    /// <param name="data">POD update request with job ID and POD details.</param>
    public async Task UpdatePodDetailsAsync(UpdatePodDetailsRequest data)
    {
        var podName = data.PodName?.Trim() ?? string.Empty;

        Log.Information(
            "UpdatePodDetails requested: job {JobId}, status {JobStatus}, podName {PodName}, podTime {PodTime}",
            data.JobId, data.JobStatus, podName, data.PodTime);

        var activeJob = await Context.TucJobs
            .AsTracking()
            .FirstOrDefaultAsync(j => j.UcjbId == data.JobId);
        var isArchived = activeJob == null;
        int? parentId;
        int? deliveryTzId;
        TucJobArchive archivedJob = null;

        if (isArchived)
        {
            archivedJob = await Context.TucJobArchives
                .AsTracking()
                .FirstOrDefaultAsync(j => j.UcjbId == data.JobId);
            if (archivedJob == null)
            {
                throw new JobNotFoundException(
                    $"Job {data.JobId} could not be completed because it no longer exists.");
            }

            parentId = archivedJob.ParentId;
            deliveryTzId = archivedJob.DeliverByTimeZoneId;
        }
        else
        {
            parentId = activeJob.ParentId;
            deliveryTzId = activeJob.DeliverByTimeZoneId;
        }

        var deliveryTimeZone = deliveryTzId.HasValue
            ? await Context.TimeZones.FindAsync(deliveryTzId.Value)
            : null;

        var completionTime = ParsePodTime(data.PodTime, deliveryTimeZone);

        if (isArchived)
        {
            archivedJob.UcjbJobDone = true;
            archivedJob.UcjbPodname = podName;
            archivedJob.UcjbComplTime = completionTime;
            archivedJob.InternalStatus = (int)InternalJobStatus.Reprice;

            if (!archivedJob.UcjbVoid)
            {
                archivedJob.UcjbStatus = data.JobStatus;
            }
        }
        else
        {
            activeJob.UcjbJobDone = true;
            activeJob.UcjbPodname = podName;
            activeJob.UcjbComplTime = completionTime;
            activeJob.InternalStatus = (int)InternalJobStatus.Reprice;

            if (!activeJob.UcjbVoid)
            {
                activeJob.UcjbStatus = data.JobStatus;
            }
        }

        var parentCompleted = false;
        if (parentId != null)
        {
            var familyLegs = await Context.TucJobs
                .Where(j => j.ParentId == parentId &&
                            j.UcjbId != parentId &&
                            j.UcjbVoid == false)
                .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbJobDone })
                .ToListAsync();

            var hasUncompletedSiblings = familyLegs
                .Any(leg => leg.UcjbId != data.JobId && !leg.UcjbJobDone);

            var isLinehaulFamily = familyLegs.Any(leg => JobLegRoles.IsLinehaul(leg.UcjbNumber));
            var finalMileLeg = familyLegs
                .FirstOrDefault(leg => JobLegRoles.FromJobNumber(leg.UcjbNumber) == JobLegRole.FinalMileDelivery);
            var finalMileDelivered = finalMileLeg is not null
                                     && (finalMileLeg.UcjbId == data.JobId || finalMileLeg.UcjbJobDone);

            if (!hasUncompletedSiblings && (!isLinehaulFamily || finalMileDelivered))
            {
                await UpdateParentJobCompletionDetailsAsync(
                    parentId.Value,
                    data.JobStatus,
                    podName,
                    completionTime,
                    isArchived);
                parentCompleted = true;
            }
        }

        await Context.SaveChangesAsync();

        Log.Information(
            "UpdatePodDetails write complete: job {JobId}, archived {IsArchived}, completionTime {CompletionTime}, "
            + "parentId {ParentId}, parentCompleted {ParentCompleted}",
            data.JobId, isArchived, completionTime, parentId, parentCompleted);
    }

    /// <summary>
    /// Re-sends all jobs assigned to a courier to their device.
    /// </summary>
    public async Task ReSendAllJobsAsync(int courierId)
    {
        await EnsureCourierVisibleAsync(courierId);
        await Context.Procedures.uspReDespatchJobByCourierIDAsync(courierId);
    }

    /// <summary>
    /// Resets the late notification flag for a job's pickup or delivery event.
    /// </summary>
    /// <param name="jobId">The job ID.</param>
    /// <param name="lateEventType">The type of late event (Pickup or Delivery).</param>
    public async Task ResetLateEventAsync(int jobId,
        int lateEventType)
    {
        switch (lateEventType)
        {
            case (int)LateEventType.Pickup:
                await Context.TucJobs
                    .Where(j => j.UcjbId == jobId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.LatePickupNotificationHasBeenSent, false));
                break;
            case (int)LateEventType.Delivery:
                await Context.TucJobs
                    .Where(j => j.UcjbId == jobId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.LateDeliveryNotificationHasBeenSent, false));
                break;
        }
    }

    /// <summary>
    /// Marks a job as late for pickup and updates the late pickup time.
    /// </summary>
    /// <param name="jobId">The job ID.</param>
    /// <param name="bookedSpeed">The booked speed short name.</param>
    /// <param name="notifiedSpeed">The notified speed short name.</param>
    /// <param name="late">The late time in minutes.</param>
    /// <param name="calculationRequired">Whether to calculate the late time based on ETA.</param>
    public async Task LatePickupAsync(
        int jobId,
        string bookedSpeed,
        string notifiedSpeed,
        int late,
        bool calculationRequired
    )
    {
        var currentDate = _clock.TenantNow;

        var time = await Context.TucJobTypes
            .Where(jt => jt.ShortName == bookedSpeed || jt.ShortName == notifiedSpeed)
            .MaxAsync(jt => jt.PickupTime);

        var job = await Context.TucJobs.AsTracking().FirstOrDefaultAsync(j => j.UcjbId == jobId);
        ArgumentNullException.ThrowIfNull(job);

        if (!job.UcjbTime.HasValue)
        {
            return;
        }

        var jobDateTime = job.UcjbDate.CombineWithTime(job.UcjbTime);
        var windowValue = job.UcjbLatePick ?? time;

        if (!windowValue.HasValue)
        {
            return;
        }

        var dueMins = (jobDateTime.AddMinutes((double)windowValue) - currentDate).TotalMinutes;
        var latePick = job.UcjbLatePick;

        if (calculationRequired)
        {
            var pickupEtaValue = late;
            late = (int)(pickupEtaValue - (int)dueMins + windowValue);
            if (latePick.GetValueOrDefault(0) == late)
            {
                return;
            }
        }

        var minsOver = late - time;
        await SaveNoteAsync(jobId: jobId, noteText: $"Late Pickup: {minsOver} mins over ETA");

        job.UcjbStatus = (int)JobStatus.LatePickup;
        job.UcjbLatePick = late;
        job.LatePickupNotificationHasBeenSent = false;

        await Context.SaveChangesAsync();
    }

    /// <summary>
    /// Marks a job as late for delivery and updates the late delivery time.
    /// </summary>
    /// <param name="jobId">The job ID.</param>
    /// <param name="bookedSpeed">The booked speed short name.</param>
    /// <param name="notifiedSpeed">The notified speed short name.</param>
    /// <param name="late">The late time in minutes.</param>
    /// <param name="calculationRequired">Whether to calculate the late time based on ETA.</param>
    public async Task LateDeliveryAsync(
        int jobId,
        string bookedSpeed,
        string notifiedSpeed,
        int late,
        bool calculationRequired
    )
    {
        var currentDate = _clock.TenantNow;

        var time = await Context.TucJobTypes
            .Where(predicate: jt => jt.ShortName == bookedSpeed || jt.ShortName == notifiedSpeed)
            .MaxAsync(selector: jt => jt.DeliveryTime);

        var job = await Context.TucJobs.AsTracking().FirstOrDefaultAsync(j => j.UcjbId == jobId);
        ArgumentNullException.ThrowIfNull(job);

        if (!job.UcjbTime.HasValue)
        {
            return;
        }

        var jobDateTime = job.UcjbDate.CombineWithTime(job.UcjbTime);
        var windowValue = job.UcjbLateDel ?? time;

        if (!windowValue.HasValue)
        {
            return;
        }

        var dueMins = (jobDateTime.AddMinutes(value: (double)windowValue) - currentDate).TotalMinutes;
        var lateDel = job.UcjbLateDel;

        if (calculationRequired)
        {
            var deliveryEtaValue = late;
            late = (int)(deliveryEtaValue - (int)dueMins + windowValue);

            if (lateDel.GetValueOrDefault(defaultValue: 0) == late)
            {
                return;
            }
        }

        var minsOver = late - time;

        await SaveNoteAsync(jobId: jobId, noteText: $"Late Delivery: {minsOver} mins over ETA");

        job.UcjbStatus = (int)JobStatus.LateDelivery;
        job.UcjbLateDel = late;
        job.LateDeliveryNotificationHasBeenSent = false;

        await Context.SaveChangesAsync();
    }

    /// <summary>
    /// Restores split jobs back to their original state.
    /// </summary>
    /// <param name="jobIds">List of job IDs to restore.</param>
    public async Task RestoreSplitJobsAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds is null or { Count: 0 })
        {
            return;
        }

        await EnsureJobsVisibleAsync(jobIds);
        await InternationalHoldRules.EnsureReleasableAsync(Context, jobIds);

        foreach (var jobId in jobIds)
        {
            await Context.Procedures.DES_stpJob_SplitJobRestoreAsync(jobId);
        }
    }

    /// <summary>
    /// Restores the given jobs back to active dispatch status, including genuinely-completed
    /// jobs (the operator confirms that in the UI). The POD name is always cleared — the board
    /// view excludes jobs that still carry one — while the captured images in S3 are left alone
    /// unless the caller archives them separately (see <see cref="RestoreJobsCoreAsync"/>).
    /// </summary>
    /// <param name="jobIds">List of job IDs to restore.</param>
    public async Task RestoreJobsAsync(IReadOnlyList<int> jobIds)
    {
        try
        {
            await RestoreJobsCoreAsync(jobIds);
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository), nameof(RestoreJobsAsync)));
            throw;
        }
    }

    /// <summary>
    /// Voids a job and optionally its related jobs, clearing all pricing fields and closing tasks.
    /// If the job is a parent, all children are also voided regardless of VoidSingleJobOnly.
    /// </summary>
    /// <param name="data">Void request containing job ID, reason, and options for voiding related jobs.</param>
    public async Task VoidJobAsync(VoidJobRequest data)
    {
        try
        {
            var hasSelection = data.SelectedJobIds is { Count: > 0 } || data.SelectedBulkJobIds is { Count: > 0 };
            if (hasSelection)
            {
                await EnsureSelectionBelongsToFamilyAsync(data);
            }

            IReadOnlyList<int> jobsToVoid = hasSelection
                ? data.SelectedJobIds ?? []
                : await ResolveJobsToVoidAsync(data);
            IReadOnlyList<int> selectedBulkJobIds = data.SelectedBulkJobIds ?? [];

            if (jobsToVoid.Count == 0 && selectedBulkJobIds.Count == 0)
            {
                return;
            }

            var courierIds = await Context.TucJobs
                .Where(jt => jobsToVoid.Contains(jt.UcjbId) && jt.UcjbCourierId.HasValue)
                .Select(jt => jt.UcjbCourierId!.Value)
                .Distinct()
                .TagWith($"VoidJob - Get Courier IDs for {jobsToVoid.Count} jobs")
                .ToListAsync();

            await Context.TucJobs
                .Where(j => jobsToVoid.Contains(j.UcjbId))
                .TagWith($"VoidJob - Update {jobsToVoid.Count} jobs")
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.UcjbStatus, (int)JobStatus.Void)
                    .SetProperty(j => j.UcjbVoid, true)
                    .SetProperty(j => j.UcjbAmount, 0)
                    .SetProperty(j => j.FuelSurchargeAmount, 0m)
                    .SetProperty(j => j.Ppdamount, 0)
                    .SetProperty(j => j.PpdexclusiveAmount, 0)
                    .SetProperty(j => j.PickupAmount, 0)
                    .SetProperty(j => j.DropoffAmount, 0)
                    .SetProperty(j => j.Nwamount, 0)
                    .SetProperty(j => j.Gssamount, 0)
                    .SetProperty(j => j.RawAmount, 0)
                    .SetProperty(j => j.PickupRawAmount, 0)
                    .SetProperty(j => j.DropoffRawAmount, 0)
                    .SetProperty(j => j.NwrawAmount, 0)
                    .SetProperty(j => j.RawBaseAmount, 0));

            await Context.PricingBreakdowns
                .Where(p => (p.JobId.HasValue && jobsToVoid.Contains(p.JobId.Value)) ||
                            (p.ChildJobId.HasValue && jobsToVoid.Contains(p.ChildJobId.Value)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.ChargeAmount, 0m)
                    .SetProperty(p => p.Total, 0)
                    .SetProperty(p => p.Included, 0)
                    .SetProperty(p => p.Charged, 0)
                    .SetProperty(p => p.CostAmount, 0)
                    .SetProperty(p => p.CostSource, (string?)null)
                    .SetProperty(p => p.CostSetAtUtc, (DateTime?)null));

            var linkedBulkJobIds = await Context.TblBulkJobs
                .Where(b => ((b.JobId.HasValue && jobsToVoid.Contains(b.JobId.Value))
                             || selectedBulkJobIds.Contains(b.BulkJobId)) && !b.Void)
                .Select(b => b.BulkJobId)
                .TagWith($"VoidJob - Find linked bulk jobs for {jobsToVoid.Count} jobs")
                .ToListAsync();

            if (linkedBulkJobIds.Count > 0)
            {
                var bulkCourierIds = await Context.TblBulkJobs
                    .Where(b => linkedBulkJobIds.Contains(b.BulkJobId) && b.CourierId.HasValue)
                    .Select(b => b.CourierId!.Value)
                    .Distinct()
                    .ToListAsync();

                courierIds = [.. courierIds.Union(bulkCourierIds)];

                await Context.TblBulkJobs
                    .Where(b => linkedBulkJobIds.Contains(b.BulkJobId))
                    .TagWith($"VoidJob - Void {linkedBulkJobIds.Count} linked bulk jobs")
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(b => b.JobStatus, (int)JobStatus.Void)
                        .SetProperty(b => b.Void, true)
                        .SetProperty(b => b.Amount, 0)
                        .SetProperty(b => b.CourierPayment, 0));

                await CloseAllBulkJobTasksAsync(linkedBulkJobIds);
                await SaveMultipleBulkNotesAsync(linkedBulkJobIds, data.VoidReason);
            }

            if (courierIds.Count > 0)
            {
                await UpdateClearListAreaOrderStatus(courierIds);
            }

            await CloseTasksByJobIdsAsync(jobsToVoid);
            await SaveNoteToMultipleJobsAsync(jobsToVoid, data.VoidReason);

            await Context.SaveChangesAsync();
        }
        catch (Exception e) when (e is not VoidSelectionException)
        {
            Log.Error(e, "Error voiding job {JobId} (SingleOnly: {VoidSingleJobOnly})",
                data.JobId, data.VoidSingleJobOnly);
            throw;
        }
    }

    /// <summary>
    /// Voids an archived job and optionally its related archived jobs, clearing all pricing fields.
    /// Unlike live job voiding, this does not update courier statuses or close tasks (not applicable to archived jobs).
    /// </summary>
    /// <param name="data">Void request containing job ID, reason, and options for voiding related jobs.</param>
    public async Task VoidArchivedJobAsync(VoidJobRequest data)
    {
        try
        {
            if (data.SelectedJobIds is { Count: > 0 } || data.SelectedBulkJobIds is { Count: > 0 })
            {
                // An archived family lists no bulk rows, so any bulk selection is refused rather than dropped.
                var family = await GetRelatedJobsMultiSelectListAsync(data.JobId, true);
                EnsureSubsetOf(data.SelectedJobIds ?? [], family.Select(f => f.Id));
                EnsureSubsetOf(data.SelectedBulkJobIds ?? [], []);
            }

            var jobsToVoid = data.SelectedJobIds is { Count: > 0 }
                ? data.SelectedJobIds
                : data.VoidSingleJobOnly
                    ? await GetArchivedJobWithChildrenAsync(data.JobId)
                    : await GetAllRelatedArchivedJobIdsIncludingParentAsync(data.JobId);

            if (jobsToVoid.Count == 0)
            {
                return;
            }

            var liveJobCount = await Context.TucJobs
                .CountAsync(j => jobsToVoid.Contains(j.UcjbId));

            if (liveJobCount > 0)
            {
                throw new InvalidOperationException(
                    $"Cannot void archived jobs: {liveJobCount} job(s) are not archived. Mixed live/archived voiding is not supported.");
            }

            await Context.TucJobArchives
                .Where(j => jobsToVoid.Contains(j.UcjbId))
                .TagWith($"VoidArchivedJob - Update {jobsToVoid.Count} archived jobs")
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.UcjbStatus, (int)JobStatus.Void)
                    .SetProperty(j => j.UcjbVoid, true)
                    .SetProperty(j => j.UcjbAmount, 0)
                    .SetProperty(j => j.FuelSurchargeAmount, 0m)
                    .SetProperty(j => j.Ppdamount, 0)
                    .SetProperty(j => j.PpdexclusiveAmount, 0)
                    .SetProperty(j => j.PickupAmount, 0)
                    .SetProperty(j => j.DropoffAmount, 0)
                    .SetProperty(j => j.Nwamount, 0)
                    .SetProperty(j => j.Gssamount, 0)
                    .SetProperty(j => j.RawAmount, 0)
                    .SetProperty(j => j.PickupRawAmount, 0)
                    .SetProperty(j => j.DropoffRawAmount, 0)
                    .SetProperty(j => j.NwrawAmount, 0)
                    .SetProperty(j => j.RawBaseAmount, 0));

            await Context.PricingBreakdownArchives
                .Where(p => p.JobId.HasValue && jobsToVoid.Contains(p.JobId.Value))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.ChargeAmount, 0m)
                    .SetProperty(p => p.Total, 0)
                    .SetProperty(p => p.Included, 0)
                    .SetProperty(p => p.Charged, 0)
                    .SetProperty(p => p.CostAmount, 0)
                    .SetProperty(p => p.CostSource, (string?)null)
                    .SetProperty(p => p.CostSetAtUtc, (DateTime?)null));


            await SaveNoteToMultipleArchivedJobsAsync(jobsToVoid, data.VoidReason);

            await Context.SaveChangesAsync();
        }
        catch (Exception e) when (e is not VoidSelectionException)
        {
            Log.Error(e, "Error voiding archived job {JobId} (SingleOnly: {VoidSingleJobOnly})",
                data.JobId, data.VoidSingleJobOnly);
            throw;
        }
    }

    /// <summary>
    /// Voids a bulk job and optionally its related jobs, updating courier statuses and closing tasks.
    /// </summary>
    /// <param name="data">Void request containing bulk job ID, reason, and options for voiding related jobs.</param>
    public async Task VoidBulkJobAsync(VoidBulkJobRequest data)
    {
        try
        {
            if (data.SelectedJobIds is { Count: > 0 })
            {
                var family = await GetRelatedJobsMultiSelectListAsync(data.BulkJobId, false, isBulkJob: true);
                EnsureSubsetOf(data.SelectedJobIds, family.Select(f => f.Id));
            }

            var jobsToVoid = data.SelectedJobIds is { Count: > 0 }
                ? data.SelectedJobIds
                : data.VoidSingleJobOnly
                    ? await GetBulkJobWithChildrenAsync(data.BulkJobId)
                    : await GetAllRelatedBulkJobIdsIncludingParentAsync(data.BulkJobId);

            await Context.TblBulkJobs
                .Where(j => jobsToVoid.Contains(j.BulkJobId))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.JobStatus, (int)JobStatus.Void)
                    .SetProperty(j => j.Void, true)
                    .SetProperty(j => j.Amount, 0)
                    .SetProperty(j => j.CourierPayment, 0));

            var courierIds = await Context.TblBulkJobs
                .Where(jt => jobsToVoid.Contains(jt.BulkJobId) && jt.CourierId.HasValue)
                .Select(jt => jt.CourierId.Value)
                .Distinct()
                .ToListAsync();

            await UpdateClearListAreaOrderStatus(courierIds);

            await CloseAllBulkJobTasksAsync(jobsToVoid);
            await SaveMultipleBulkNotesAsync(jobsToVoid, data.VoidReason);
        }
        catch (Exception e) when (e is not VoidSelectionException)
        {
            Log.Error(e, "Error voiding job {JobId} (SingleOnly: {VoidSingleJobOnly})",
                data.BulkJobId, data.VoidSingleJobOnly);
            throw;
        }
    }

    /// <summary>
    /// Reverses a job split, merging child jobs back into the parent.
    /// </summary>
    /// <param name="jobId">The job ID to unsplit.</param>
    /// <returns>Status message from the unsplit operation.</returns>
    public async Task<string> UnSplitJobAsync(int jobId)
    {
        await EnsureJobsVisibleAsync([jobId]);

        var message = new OutputParameter<string>();
        var returnValue = new OutputParameter<int>();

        await Context.Procedures.DES_stpJob_UnSplitAsync(jobId, message, returnValue);
        return message.Value;
    }

    /// <summary>
    /// Adds a new pricing breakdown component to a job or prebook job.
    /// </summary>
    /// <param name="viewModel">The charge details to add.</param>
    /// <param name="isArchived">True if adding to an archived job.</param>
    /// <returns>The ID of the newly created pricing breakdown record.</returns>
    public Task<int> AddJobPriceBreakdownAsync(ChargeViewModel viewModel, bool isArchived = false) =>
        WithPricingReasonAsync(viewModel.PrebookJobId ?? viewModel.ChildJobId, isArchived, viewModel.Reason,
            () => AddJobPriceBreakdownCoreAsync(viewModel, isArchived), prebook: viewModel.PrebookJobId.HasValue);

    private async Task<int> AddJobPriceBreakdownCoreAsync(ChargeViewModel viewModel, bool isArchived)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(viewModel.Name))
            {
                throw new ArgumentException("Charge name is required", nameof(viewModel));
            }

            if (viewModel.Name.Length > 100)
            {
                throw new ArgumentException("Charge name cannot exceed 100 characters", nameof(viewModel));
            }

            if (viewModel.ChildJobId is null && viewModel.PrebookJobId is null)
            {
                return 0;
            }

            var isPrebook = viewModel.PrebookJobId.HasValue;

            if (!isPrebook && viewModel.ChildJobId.HasValue
                           && await IsSplitChildAsync(viewModel.ChildJobId.Value, isArchived))
            {
                throw new InvalidOperationException(
                    $"Job {viewModel.ChildJobId} is a split child — pricing is managed on its parent job.");
            }

            int effectiveJobId;
            if (!isPrebook && viewModel.ChildJobId.HasValue)
            {
                effectiveJobId = isArchived
                    ? await Context.GetEffectiveArchiveJobIdAsync(viewModel.ChildJobId.Value)
                    : await Context.GetEffectiveJobIdAsync(viewModel.ChildJobId.Value);
            }
            else
            {
                effectiveJobId = await Context.GetEffectiveJobBookingIdAsync(viewModel.PrebookJobId ?? 0);
            }

            if (effectiveJobId == 0)
            {
                var jobIdentifier = isPrebook
                    ? $"PrebookJobId {viewModel.PrebookJobId}"
                    : $"ChildJobId {viewModel.ChildJobId}";
                throw new InvalidOperationException($"Job not found: {jobIdentifier}");
            }

            var note = $"Added price component: {viewModel.Name} for ${viewModel.Amount:F2}";

            if (isArchived && !isPrebook)
            {
                var isEditableArchivedSplit = await IsEditableArchivedSplitParentAsync(effectiveJobId);
                if (isEditableArchivedSplit)
                {
                    await ThrowIfSplitRevenueLockedAsync(effectiveJobId);
                }

                var archiveItem = new PricingBreakdownArchive
                {
                    ChargeAmount = viewModel.Amount,
                    ChargeName = viewModel.Name,
                    JobId = effectiveJobId,
                    CostAmount = viewModel.CostAmount,
                    PricingBreakdownTypeId = await PricingBreakdownTypes.ResolveAsync(Context, viewModel.Name, false),
                    CostSource = viewModel.CostAmount.GetValueOrDefault() != 0m ? PricingBreakdownCostSources.Manual : null,
                    CostSetAtUtc = viewModel.CostAmount.GetValueOrDefault() != 0m ? DateTime.UtcNow : null
                };

                await Context.PricingBreakdownArchives.AddAsync(archiveItem);
                await Context.SaveChangesAsync();

                await SetArchiveJobAsManuallyPriceAsync(effectiveJobId, note);

                if (isEditableArchivedSplit)
                {
                    await RewriteArchivedSplitParentAsync(effectiveJobId);
                }
                else
                {
                    await RecalculateJobAmountFromBreakdownAsync(
                        effectiveJobId, null, viewModel.ChildJobId, isArchived: true);
                }

                return archiveItem.PricingBreakdownId;
            }

            var item = new PricingBreakdown
            {
                ChargeAmount = viewModel.Amount,
                ChargeName = viewModel.Name,
                JobId = !isPrebook ? effectiveJobId : null,
                PrebookJobId = isPrebook ? effectiveJobId : null,
                CostAmount = viewModel.CostAmount,
                ChildJobId = !isPrebook && viewModel.ChildJobId == effectiveJobId ? null : viewModel.ChildJobId,
                PricingBreakdownTypeId = await PricingBreakdownTypes.ResolveAsync(Context, viewModel.Name, false),
                CostSource = viewModel.CostAmount.GetValueOrDefault() != 0m ? PricingBreakdownCostSources.Manual : null,
                CostSetAtUtc = viewModel.CostAmount.GetValueOrDefault() != 0m ? DateTime.UtcNow : null
            };

            switch (isPrebook)
            {
                case true:
                    await SetPrebookJobAsManuallyPriceAsync(viewModel.PrebookJobId.Value, note);
                    break;
                default:
                    if (viewModel.ChildJobId != null)
                    {
                        await SetJobAsManuallyPriceAsync(viewModel.ChildJobId.Value, note);
                    }

                    break;
            }

            await Context.PricingBreakdowns.AddAsync(item);
            await Context.SaveChangesAsync();

            if (await IsLiveSplitParentAsync(item.JobId, isArchived: false))
            {
                await PricingBreakdownAllocation.RewriteAllocationsForParentAsync(Context, item.JobId!.Value);
                await SetSplitParentAmountFromItemsAsync(item.JobId!.Value, isArchived: false);
            }
            else
            {
                await RecalculateJobAmountFromBreakdownAsync(
                    item.JobId, item.PrebookJobId, item.ChildJobId, isArchived: false);
            }

            return item.PricingBreakdownId;
        }
        catch (DbUpdateException e)
        {
            Log.Error(e.InnerException ?? e,
                "Database error in AddJobPriceBreakdownAsync. ViewModel: {@ViewModel}, IsArchived: {IsArchived}",
                viewModel, isArchived);
            throw;
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(AddJobPriceBreakdownAsync)));
            throw;
        }
    }

    /// <summary>
    /// Updates an existing pricing breakdown component.
    /// </summary>
    /// <param name="viewModel">The updated charge details.</param>
    /// <param name="isArchived">True if updating an archived job's pricing breakdown.</param>
    // A charge row belongs to a job through JobId, or ChildJobId for a split leg's line. Prebook ids
    // share the job id space, so only staff may reach a prebook charge; a scoped caller proved access
    // to a job (tblJob), never to a booking.
    private IQueryable<PricingBreakdown> BreakdownsOfJob(int chargeId, int? jobId, int? prebookJobId)
    {
        var rows = Context.PricingBreakdowns.Where(p => p.PricingBreakdownId == chargeId);
        if (prebookJobId.HasValue)
        {
            return Context.CurrentBypassFilters ? rows.Where(p => p.PrebookJobId == prebookJobId) : rows.Where(_ => false);
        }

        return rows.Where(p => p.JobId == jobId || p.ChildJobId == jobId
                               || (Context.CurrentBypassFilters && p.PrebookJobId == jobId));
    }

    private IQueryable<PricingBreakdownArchive> ArchivedBreakdownsOfJob(int chargeId, int? jobId) =>
        Context.PricingBreakdownArchives
            .Where(p => p.PricingBreakdownId == chargeId && (p.JobId == jobId || p.ChildJobId == jobId));

    public Task<bool> UpdateJobPriceBreakdownAsync(ChargeViewModel viewModel, bool isArchived = false) =>
        WithPricingReasonAsync(viewModel.PrebookJobId ?? viewModel.JobId, isArchived, viewModel.Reason,
            () => UpdateJobPriceBreakdownCoreAsync(viewModel, isArchived), prebook: viewModel.PrebookJobId.HasValue);

    private async Task<bool> UpdateJobPriceBreakdownCoreAsync(ChargeViewModel viewModel, bool isArchived)
    {
        if (viewModel.JobId is null && viewModel.PrebookJobId is null)
        {
            return false;
        }

        var targetJobId = viewModel.ChildJobId ?? viewModel.JobId;
        if (viewModel.PrebookJobId is null && targetJobId.HasValue
                                           && await IsSplitChildAsync(targetJobId.Value, isArchived))
        {
            throw new InvalidOperationException(
                $"Job {targetJobId} is a split child — pricing is managed on its parent job.");
        }

        // A renamed free-text line is re-typed from its new name (accessorial lines keep theirs). A changed cost is a
        // manual cost, so it survives a reprice (CostSource); an unchanged cost keeps whatever source it already had.
        var nowUtc = DateTime.UtcNow;
        var cost = Math.Round(viewModel.CostAmount ?? 0m, 4); // column is decimal(18,4): compare like with like
        int? retypedTo;
        int rowsAffected;
        if (isArchived)
        {
            var existing = await ArchivedBreakdownsOfJob(viewModel.ChargeId, viewModel.JobId)
                .Select(p => new { p.ChargeName, p.IsAccessorial }).FirstOrDefaultAsync();
            retypedTo = existing is { IsAccessorial: false } && existing.ChargeName != viewModel.Name
                ? await PricingBreakdownTypes.ResolveAsync(Context, viewModel.Name, false)
                : null;
            rowsAffected = await ArchivedBreakdownsOfJob(viewModel.ChargeId, viewModel.JobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.ChargeAmount, viewModel.Amount)
                    .SetProperty(p => p.ChargeName, viewModel.Name)
                    .SetProperty(p => p.PricingBreakdownTypeId, p => retypedTo ?? p.PricingBreakdownTypeId)
                    .SetProperty(p => p.CostSource, p => (p.CostAmount ?? 0m) != cost ? PricingBreakdownCostSources.Manual : p.CostSource)
                    .SetProperty(p => p.CostSetAtUtc, p => (p.CostAmount ?? 0m) != cost ? nowUtc : p.CostSetAtUtc)
                    .SetProperty(p => p.CostAmount, viewModel.CostAmount));
        }
        else
        {
            var existing = await BreakdownsOfJob(viewModel.ChargeId, viewModel.JobId, viewModel.PrebookJobId)
                .Select(p => new { p.ChargeName, p.IsAccessorial }).FirstOrDefaultAsync();
            retypedTo = existing is { IsAccessorial: false } && existing.ChargeName != viewModel.Name
                ? await PricingBreakdownTypes.ResolveAsync(Context, viewModel.Name, false)
                : null;
            rowsAffected = await BreakdownsOfJob(viewModel.ChargeId, viewModel.JobId, viewModel.PrebookJobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.ChargeAmount, viewModel.Amount)
                    .SetProperty(p => p.ChargeName, viewModel.Name)
                    .SetProperty(p => p.PricingBreakdownTypeId, p => retypedTo ?? p.PricingBreakdownTypeId)
                    .SetProperty(p => p.CostSource, p => (p.CostAmount ?? 0m) != cost ? PricingBreakdownCostSources.Manual : p.CostSource)
                    .SetProperty(p => p.CostSetAtUtc, p => (p.CostAmount ?? 0m) != cost ? nowUtc : p.CostSetAtUtc)
                    .SetProperty(p => p.CostAmount, viewModel.CostAmount));
        }

        if (rowsAffected == 0)
        {
            return false;
        }

        var note = string.Create(_infoService.GetCulture(),
            $"Updated price breakdown: {viewModel.Name} charge amount changed to {viewModel.Amount:C}");

        if (viewModel.PrebookJobId != null)
        {
            await SetPrebookJobAsManuallyPriceAsync(viewModel.PrebookJobId.Value, note);
        }
        else if (viewModel.JobId != null && !isArchived)
        {
            await SetJobAsManuallyPriceAsync(viewModel.JobId.Value, note);
        }
        else if (viewModel.JobId != null)
        {
            await SetArchiveJobAsManuallyPriceAsync(viewModel.JobId.Value, note);
        }

        if (await IsLiveSplitParentAsync(viewModel.JobId, isArchived))
        {
            await PricingBreakdownAllocation.RewriteAllocationsForParentAsync(Context, viewModel.JobId!.Value);
            await SetSplitParentAmountFromItemsAsync(viewModel.JobId!.Value, isArchived: false);
        }
        else
        {
            await RecalculateJobAmountFromBreakdownAsync(
                viewModel.JobId, viewModel.PrebookJobId, viewModel.ChildJobId, isArchived);
        }

        return true;
    }

    /// <summary>
    /// Deletes a pricing breakdown component from a job.
    /// </summary>
    /// <param name="chargeId">The pricing breakdown ID to delete.</param>
    /// <param name="jobId">The job the caller was authorised for; the charge must belong to it.</param>
    /// <param name="isArchived">True if deleting from an archived job.</param>
    public async Task<bool> DeleteJobPriceBreakdownAsync(int chargeId, int jobId, bool isArchived = false,
        string reason = null, bool suppressRuleCharge = false)
    {
        var prebook = !isArchived && Context.CurrentBypassFilters && await Context.PricingBreakdowns.AnyAsync(p =>
            p.PricingBreakdownId == chargeId && p.PrebookJobId == jobId && p.JobId == null && p.ChildJobId == null);
        return await WithPricingReasonAsync(jobId, isArchived, reason,
            () => DeleteJobPriceBreakdownCoreAsync(chargeId, jobId, isArchived, suppressRuleCharge, reason), prebook);
    }

    private async Task<bool> DeleteJobPriceBreakdownCoreAsync(int chargeId, int jobId, bool isArchived,
        bool suppressRuleCharge = false, string reason = null)
    {
        if (isArchived)
        {
            var archiveBreakdown = await ArchivedBreakdownsOfJob(chargeId, jobId).FirstOrDefaultAsync();
            if (archiveBreakdown == null)
            {
                return false;
            }

            var archiveJobId = archiveBreakdown.JobId;
            var isEditableArchivedSplit = archiveJobId.HasValue
                                          && archiveBreakdown.ChildJobId == null
                                          && await IsEditableArchivedSplitParentAsync(archiveJobId.Value);
            if (isEditableArchivedSplit)
            {
                await ThrowIfSplitRevenueLockedAsync(archiveJobId!.Value);
            }

            Context.PricingBreakdownArchives.Remove(archiveBreakdown);
            await Context.SaveChangesAsync();

            if (archiveJobId != null)
            {
                await SetArchiveJobAsManuallyPriceAsync(archiveJobId.Value,
                    $"Deleted {chargeId} - {archiveBreakdown.ChargeName} - {archiveBreakdown.ChargeAmount}");
            }

            if (isEditableArchivedSplit)
            {
                // The archive table has no FK cascade, so the item's leg rows go explicitly.
                await Context.PricingBreakdownAllocationArchives
                    .Where(a => a.ParentPricingBreakdownId == chargeId)
                    .ExecuteDeleteAsync();
                await RewriteArchivedSplitParentAsync(archiveJobId!.Value);
                return true;
            }

            await RecalculateJobAmountFromBreakdownAsync(
                archiveJobId, null, null, isArchived: true);
            return true;
        }

        var breakdown = await BreakdownsOfJob(chargeId, jobId, prebookJobId: null).FirstOrDefaultAsync();
        if (breakdown == null)
        {
            return false;
        }

        var note = $"Deleted {chargeId} - {breakdown.ChargeName} - {breakdown.ChargeAmount}";

        var isPrebook = breakdown.PrebookJobId.HasValue;
        switch (isPrebook)
        {
            case true:
                if (breakdown.PrebookJobId != null)
                {
                    await SetPrebookJobAsManuallyPriceAsync(breakdown.PrebookJobId.Value, note);
                }

                break;
            default:
                if (breakdown.JobId != null)
                {
                    await SetJobAsManuallyPriceAsync(breakdown.JobId.Value, note);
                }

                break;
        }

        var deletedJobId = breakdown.JobId;
        var deletedPrebookId = breakdown.PrebookJobId;
        var deletedChildJobId = breakdown.ChildJobId;
        // The charge row behind a distance-rule line, found before the delete removes it, so it can be kept off on re-rate.
        var ruleChargeJobId = breakdown.ChildJobId ?? breakdown.JobId;
        var ruleChargeId = suppressRuleCharge && !isPrebook && ruleChargeJobId != null
            ? await Context.JobAccessorialCharges
                .Where(j => j.JobId == ruleChargeJobId && j.AppliedByRule
                            && Context.AccessorialCharges.Any(a => a.AccessorialChargeId == j.AccessorialChargeId
                                                                   && a.Name == breakdown.ChargeName))
                .Select(j => (int?)j.AccessorialChargeId)
                .FirstOrDefaultAsync()
            : null;

        Context.PricingBreakdowns.Remove(breakdown);
        await Context.SaveChangesAsync();

        if (ruleChargeId != null)
        {
            if (!await Context.JobAccessorialChargeSuppressions.AnyAsync(s =>
                    s.JobId == ruleChargeJobId && s.AccessorialChargeId == ruleChargeId))
            {
                Context.JobAccessorialChargeSuppressions.Add(new JobAccessorialChargeSuppression
                {
                    JobId = ruleChargeJobId!.Value,
                    AccessorialChargeId = ruleChargeId.Value,
                    SuppressedByUtc = DateTime.UtcNow,
                    Reason = reason
                });
                await Context.SaveChangesAsync();
            }

            // The line is gone, so the charge row behind it goes too; left behind it would be added back into every preview.
            await Context.JobAccessorialCharges
                .Where(j => j.JobId == ruleChargeJobId && j.AccessorialChargeId == ruleChargeId && j.AppliedByRule)
                .ExecuteDeleteAsync();
        }

        if (await IsLiveSplitParentAsync(deletedJobId, isArchived: false))
        {
            await PricingBreakdownAllocation.RewriteAllocationsForParentAsync(Context, deletedJobId!.Value);
            await SetSplitParentAmountFromItemsAsync(deletedJobId!.Value, isArchived: false);
        }
        else
        {
            await RecalculateJobAmountFromBreakdownAsync(
                deletedJobId, deletedPrebookId, deletedChildJobId, isArchived: false);
        }

        return true;
    }

    /// <summary>
    /// Updates the delivery address for a job (active or archived).
    /// </summary>
    /// <param name="request">Request containing job ID and new address details.</param>
    public async Task UpdateDeliveryAddressAsync(UpdateAddressRequest request)
    {
        try
        {
            var address = request.Address;
            var isArchived = await IsJobArchived(request.JobId);

            var fullAddress = CombineAddressLines(address);
            var suburbId = await ResolveSuburbIdAsync(address);

            if (!isArchived)
            {
                await PinRouteKeyBeforePointChangeAsync(request.JobId);
            }

            if (isArchived)
            {
                await Context.TucJobArchives
                    .Where(j => j.UcjbId == request.JobId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.DeliveryLatitude, address.Latitude)
                        .SetProperty(j => j.DeliveryLongitude, address.Longitude)
                        .SetProperty(j => j.DeliveryAddressLine1, address.AddressLine1)
                        .SetProperty(j => j.DeliveryAddressLine2, address.AddressLine2)
                        .SetProperty(j => j.DeliveryAddressLine3, address.AddressLine3)
                        .SetProperty(j => j.DeliveryAddressLine4, address.AddressLine4)
                        .SetProperty(j => j.DeliveryAddressLine5, address.AddressLine5)
                        .SetProperty(j => j.DeliveryAddressLine6, address.AddressLine6)
                        .SetProperty(j => j.DeliveryAddressLine7, address.AddressLine7)
                        .SetProperty(j => j.DeliveryAddressLine8, address.AddressLine8)
                        .SetProperty(j => j.UcjbToAddr, fullAddress)
                        .SetProperty(j => j.UcjbTo, j => suburbId ?? j.UcjbTo));

                return;
            }

            var rowsAffected = await Context.TucJobs
                .Where(j => j.UcjbId == request.JobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.DeliveryLatitude, address.Latitude)
                    .SetProperty(j => j.DeliveryLongitude, address.Longitude)
                    .SetProperty(j => j.DeliveryAddressLine1, address.AddressLine1)
                    .SetProperty(j => j.DeliveryAddressLine2, address.AddressLine2)
                    .SetProperty(j => j.DeliveryAddressLine3, address.AddressLine3)
                    .SetProperty(j => j.DeliveryAddressLine4, address.AddressLine4)
                    .SetProperty(j => j.DeliveryAddressLine5, address.AddressLine5)
                    .SetProperty(j => j.DeliveryAddressLine6, address.AddressLine6)
                    .SetProperty(j => j.DeliveryAddressLine7, address.AddressLine7)
                    .SetProperty(j => j.DeliveryAddressLine8, address.AddressLine8)
                    .SetProperty(j => j.UcjbToAddr, fullAddress)
                    .SetProperty(j => j.UcjbTo, j => suburbId ?? j.UcjbTo));

            if (rowsAffected == 0)
            {
                throw new ArgumentException($"Job with ID {request.JobId} not found", nameof(request));
            }

            await CascadeAddressToFamilyLegAsync(request, JobLegRole.FinalMileDelivery, UpdateDeliveryAddressAsync);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(ex, nameof(JobRepository),
                    nameof(UpdateDeliveryAddressAsync)));
            throw;
        }
    }

    /// <summary>
    /// Updates the pickup address for a job (active or archived).
    /// </summary>
    /// <param name="request">Request containing job ID and new address details.</param>
    public async Task UpdatePickupAddressAsync(UpdateAddressRequest request)
    {
        try
        {
            var address = request.Address;
            var isArchived = await IsJobArchived(request.JobId);

            var fullAddress = CombineAddressLines(address);
            var suburbId = await ResolveSuburbIdAsync(address);

            if (!isArchived)
            {
                await PinRouteKeyBeforePointChangeAsync(request.JobId);
            }

            if (isArchived)
            {
                await Context.TucJobArchives
                    .Where(j => j.UcjbId == request.JobId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.PickUpLatitude, address.Latitude)
                        .SetProperty(j => j.PickUpLongitude, address.Longitude)
                        .SetProperty(j => j.PickupAddressLine1, address.AddressLine1)
                        .SetProperty(j => j.PickupAddressLine2, address.AddressLine2)
                        .SetProperty(j => j.PickupAddressLine3, address.AddressLine3)
                        .SetProperty(j => j.PickupAddressLine4, address.AddressLine4)
                        .SetProperty(j => j.PickupAddressLine5, address.AddressLine5)
                        .SetProperty(j => j.PickupAddressLine6, address.AddressLine6)
                        .SetProperty(j => j.PickupAddressLine7, address.AddressLine7)
                        .SetProperty(j => j.PickupAddressLine8, address.AddressLine8)
                        .SetProperty(j => j.UcjbFromAddr, fullAddress)
                        .SetProperty(j => j.UcjbFrom, j => suburbId ?? j.UcjbFrom));

                return;
            }

            var rowsAffected = await Context.TucJobs
                .Where(j => j.UcjbId == request.JobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.PickUpLatitude, address.Latitude)
                    .SetProperty(j => j.PickUpLongitude, address.Longitude)
                    .SetProperty(j => j.PickupAddressLine1, address.AddressLine1)
                    .SetProperty(j => j.PickupAddressLine2, address.AddressLine2)
                    .SetProperty(j => j.PickupAddressLine3, address.AddressLine3)
                    .SetProperty(j => j.PickupAddressLine4, address.AddressLine4)
                    .SetProperty(j => j.PickupAddressLine5, address.AddressLine5)
                    .SetProperty(j => j.PickupAddressLine6, address.AddressLine6)
                    .SetProperty(j => j.PickupAddressLine7, address.AddressLine7)
                    .SetProperty(j => j.PickupAddressLine8, address.AddressLine8)
                    .SetProperty(j => j.UcjbFromAddr, fullAddress)
                    .SetProperty(j => j.UcjbFrom, j => suburbId ?? j.UcjbFrom));

            if (rowsAffected == 0)
            {
                throw new ArgumentException($"Job with ID {request.JobId} not found", nameof(request));
            }

            await CascadeAddressToFamilyLegAsync(request, JobLegRole.LinehaulPickup, UpdatePickupAddressAsync);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(ex, nameof(JobRepository),
                    nameof(UpdatePickupAddressAsync)));
            throw;
        }
    }

    /// <summary>
    /// Updates a single property on a job (active or archived).
    /// </summary>
    /// <param name="jobId">The job ID to update.</param>
    /// <param name="field">The property to update.</param>
    /// <param name="value">The new value.</param>
    public async Task UpdateJobAsync(
        int jobId,
        JobProperty field,
        string value
    )
    {
        try
        {
            var isArchived = await IsJobArchived(jobId);
            if (isArchived)
            {
                await UpdateTucJobArchiveAsync(jobId, field, value);
                return;
            }

            await UpdateTucJobAsync(jobId, field, value);
        }
        catch (Exception e)
        {
            Log.Error(e, "An error occured updating Job {JobId}", jobId);
            throw;
        }
    }

    /// <summary>
    /// Releases a bulk job (and any children) to live dispatch, creating a TblBulkRun if one
    /// doesn't exist yet and invoking UTL_stpJob_InsertFromTblBulkJob for each releasable row.
    /// Returns the live job numbers that were released, in book-date order, so the caller
    /// can show them to the operator and let them copy/paste into the search filter.
    ///
    /// Throws InvalidOperationException for the conditions that were previously silent
    /// "commit-with-no-work" returns: bulk job not found, all children already released, or
    /// the SP completed but no matching live tucJob exists afterward.
    /// </summary>
    /// <param name="bulkJobId">The bulk job ID to release.</param>
    /// <returns>The released job numbers, in book-date order.</returns>
    public async Task<IReadOnlyList<string>> ReleaseBulkJobByIdAsync(int bulkJobId)
    {
        var strategy = Context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();

            try
            {
                var currentTenantTime = _clock.TenantNow;
                var releaseNote = $"Bulk Job Released Manually at {currentTenantTime:dd/MM/yyyy HH:mm}\r\n";

                var updatedCount = await Context.TblBulkJobs
                    .Where(BulkJobFamily.MemberOf(bulkJobId))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(b => b.BookDate, currentTenantTime)
                        .SetProperty(b => b.Notes, b => releaseNote + (b.Notes ?? string.Empty)));

                if (updatedCount == 0)
                {
                    throw new InvalidOperationException(
                        $"Bulk job {bulkJobId} not found — no parent or child rows matched.");
                }

                var releasable = await Context.TblBulkJobs
                    .Where(BulkJobFamily.MemberOf(bulkJobId))
                    .Where(b => !b.Done && b.JobId == null && !b.Void)
                    .OrderBy(b => b.BookDate)
                    .ThenBy(b => b.BookTime)
                    .ThenBy(b => b.BulkJobId)
                    .Select(b => new { b.BulkJobId, b.JobNumber, b.ClientCode })
                    .ToListAsync();

                if (releasable.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"Bulk job {bulkJobId} has no releasable rows — every row in the family has already "
                        + "been released to live dispatch, or has been voided.");
                }

                var releasableIds = releasable.Select(r => (int?)r.BulkJobId).ToList();
                var runName = await Context.TblBulkJobRuns
                    .Where(jr => releasableIds.Contains(jr.BulkJobId))
                    .Join(Context.TblBulkRuns,
                        jr => jr.RunId,
                        r => r.Id,
                        (jr, r) => r.Name)
                    .FirstOrDefaultAsync();

                if (string.IsNullOrEmpty(runName))
                {
                    runName = releasable[0].ClientCode + currentTenantTime.ToString("HHmm");

                    var newRun = new TblBulkRun
                    {
                        Name = runName,
                        Mins = null,
                        Kms = null,
                        CourierId = null,
                        Status = 0,
                        Revenue = null,
                        Payout = null,
                        CourierPercentage = null,
                        GoogleRouteResponse = null,
                        Created = currentTenantTime,
                        LastModified = currentTenantTime
                    };
                    await Context.TblBulkRuns.AddAsync(newRun);
                    await Context.SaveChangesAsync();

                    var jobRuns = releasable.Select(r => new TblBulkJobRun
                    {
                        RunId = newRun.Id,
                        BulkJobId = r.BulkJobId,
                        PickRunOrder = null
                    }).ToList();
                    await Context.TblBulkJobRuns.AddRangeAsync(jobRuns);
                    await Context.SaveChangesAsync();
                }

                foreach (var row in releasable)
                {
                    await Context.Procedures.UTL_stpJob_InsertFromTblBulkJobAsync(
                        bulkJobID: row.BulkJobId,
                        runName: runName,
                        courierID: null,
                        runStatus: null,
                        jobBookingID: null,
                        returnValue: null,
                        cancellationToken: CancellationToken.None
                    );
                }

                var jobNumbers = releasable.Select(r => r.JobNumber).ToList();
                var liveJobCount = await Context.TucJobs
                    .Where(j => jobNumbers.Contains(j.UcjbNumber) && !j.UcjbVoid)
                    .CountAsync();

                if (liveJobCount != jobNumbers.Count)
                {
                    throw new InvalidOperationException(
                        $"Bulk release for {bulkJobId} expected {jobNumbers.Count} live jobs " +
                        $"({string.Join(", ", jobNumbers)}) but only {liveJobCount} are present and not voided. " +
                        "The insert stored procedure or a trigger may have failed silently — investigate before retrying.");
                }

                await transaction.CommitAsync();
                return (IReadOnlyList<string>)jobNumbers;
            }
            catch (Exception e)
            {
                await transaction.RollbackAsync();
                Log.Error(e, "{Message}",
                    ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                        nameof(ReleaseBulkJobByIdAsync)));
                throw;
            }
        });
    }

    /// <summary>
    /// Creates a new job with minimal required information for quick entry by running the
    /// legacy DD_stpJob_InsertExcelerator stored procedure (source = DespatchWeb, not held).
    /// Job-number generation and speed lookup happen here; the proc owns the authoritative
    /// tucJob insert. Pricing is passed through as a fixed amount.
    /// </summary>
    /// <param name="request">Job creation request with addresses, client, and speed.</param>
    /// <returns>The ID of the newly created job and the job number generated for it.</returns>
    public async Task<QuickAddJobResult> QuickAddJobAsync(JobCreateViewModel request)
    {
        // The proc takes the client id as given; a branch-limited caller may only create for a client in their own list.
        if (Context.CurrentIsBranchScoped && !await Context.TucClients.AnyAsync(c => c.UcclId == request.ClientId))
        {
            throw new ClientNotFoundException($"Client {request.ClientId} was not found.");
        }

        try
        {
            var now = _infoService.GetCurrentTenantTime();
            var staffInfo = await _infoService.GetStaffInfoAsync()
                            ?? throw new InvalidOperationException("Unable to resolve staff info for quick add job.");

            var jobNumber = await GenerateJobNumberAsync(staffInfo.Id, request.SpeedId);
            var speed = await GetJobTypeByIdAsync(request.SpeedId);

            var jobInput = BuildQuickAddInputModel(request, staffInfo, jobNumber, speed.UcjtName, now);

            return new QuickAddJobResult(await InsertQuickAddJobViaProcAsync(jobInput), jobNumber);
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository), nameof(QuickAddJobAsync)));
            throw;
        }
    }

    /// <summary>
    /// Records an inter-courier charge as a <see cref="CourierDeduction"/> against the "from" courier
    /// and a <see cref="CourierExtraPayment"/> to the "to" courier. Accounts picks both up in the
    /// normal settlement / contractor-invoice runs. Both rows are saved in one transaction.
    /// </summary>
    /// <param name="viewModel">The inter-courier charge details including from/to courier and amount.</param>
    public async Task AddInterCourierChargeAsync(InterCourierChargeViewModel viewModel)
    {
        try
        {
            if (viewModel.FromCourierId == viewModel.ToCourierId)
            {
                throw new InvalidOperationException("From and To courier must be different.");
            }

            if (Math.Round(viewModel.Amount, 2) == 0m)
            {
                throw new InvalidOperationException("Amount must be non-zero.");
            }

            var currentTime = _clock.TenantNow;

            await using var context = await _contextFactory.CreateDbContextAsync();

            var deductionTypeId = await context.DeductionTypes
                .Where(t => t.Name == IccTypeName && t.IsActive)
                .Select(t => (int?)t.Id)
                .FirstOrDefaultAsync();
            var extraPaymentTypeId = await context.ExtraPaymentTypes
                .Where(t => t.Name == IccTypeName && t.IsActive)
                .Select(t => (int?)t.Id)
                .FirstOrDefaultAsync();

            if (deductionTypeId is null || extraPaymentTypeId is null)
            {
                throw new InvalidOperationException(
                    $"The '{IccTypeName}' deduction/extra payment type is missing or inactive.");
            }

            var (deduction, extraPayment) = BuildIccAdjustments(
                viewModel, deductionTypeId.Value, extraPaymentTypeId.Value, currentTime);

            var strategy = context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await context.Database.BeginTransactionAsync();
                context.CourierDeductions.Add(deduction);
                context.CourierExtraPayments.Add(extraPayment);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
            });
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(AddInterCourierChargeAsync)));
            throw;
        }
    }

    /// <summary>
    /// Updates the read status for multiple jobs in a single atomic operation.
    /// </summary>
    /// <param name="data">Request containing job IDs and whether to mark as read or unread.</param>
    public async Task BulkUpdateReadStatusAsync(BulkReadUpdateRequestModel data)
    {
        var jobIds = data.JobIds;
        if (jobIds == null || jobIds.Count == 0)
        {
            return;
        }

        var currentTenantTime = _clock.TenantNow;
        var staffId = _infoService.GetStaffIdOrNull();
        var shouldMarkAsRead = data.ShouldMarkAsRead;

        await Context.TucJobReadTrackers
            .Where(t => jobIds.Contains(t.JobId))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.HasBeenRead, shouldMarkAsRead)
                .SetProperty(t => t.ReadTimestamp, currentTenantTime)
                .SetProperty(t => t.ReadByStaffId, staffId));

        var existingTrackerJobIds = await Context.TucJobReadTrackers
            .Where(t => jobIds.Contains(t.JobId))
            .Select(t => t.JobId)
            .ToListAsync();

        var jobIdsNeedingTracker = await Context.TucJobs
            .Where(j => jobIds.Contains(j.UcjbId) && !existingTrackerJobIds.Contains(j.UcjbId))
            .Select(j => j.UcjbId)
            .ToListAsync();

        foreach (var jobId in jobIdsNeedingTracker)
        {
            Context.TucJobReadTrackers.Add(new TucJobReadTracker
            {
                JobId = jobId,
                HasBeenRead = shouldMarkAsRead,
                ReadByStaffId = staffId,
                ReadTimestamp = currentTenantTime
            });
        }

        if (jobIdsNeedingTracker.Count > 0)
        {
            await Context.SaveChangesAsync();
        }
    }

    /// <summary>
    /// Updates or creates package/parcel items for a job.
    /// </summary>
    /// <param name="jobId">The job ID to update packages for.</param>
    /// <param name="parcels">List of parcel dimensions to add or update.</param>
    /// <param name="calculateDimsOncePerJob"></param>
    public async Task UpdatePackagesForJobAsync(int jobId,
        [CanBeNull] IReadOnlyList<ParcelDimensions> parcels,
        bool? calculateDimsOncePerJob = null)
    {
        try
        {
            parcels ??= [];

            if (await IsJobArchived(jobId))
            {
                await UpdatePackagesForArchivedJobAsync(jobId, parcels, calculateDimsOncePerJob);
                return;
            }

            var effectiveJobId = await Context.GetEffectiveJobIdAsync(jobId);
            var childJobId = await IsStopJob(jobId) ? jobId : (int?)null;

            Log.Information(
                "UpdatePackages for Job {JobId} (effective {EffectiveJobId}, child {ChildJobId}): {Count} parcels",
                jobId, effectiveJobId, childJobId, parcels.Count);

            var strategy = Context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await Context.Database.BeginTransactionAsync();

                // Reconcile in place: tucJobItems carries a totals trigger that rewrites the job row (and
                // notifies the courier app) per statement, so delete-all-then-reinsert surfaces partial totals.
                var scoped = await Context.TucJobItems.AsTracking()
                    .Where(i => i.JobId == effectiveJobId &&
                                (childJobId == null || i.ChildJobId == childJobId))
                    .OrderBy(i => i.ItemId)
                    .ToListAsync();
                var existing = InDisplayOrder(scoped.Where(i => i.ChildJobId == childJobId)).ToList();
                var changeNote = PackageChangeNoteText(existing.Where(IsActiveLine)
                    .Select(i => new PackageChangeNote.Line(i.Notes, i.Length, i.Depth, i.Height, i.Weight, i.Items))
                    .ToList(), parcels);

                var nextItemId = (await Context.TucJobItems
                    .Where(i => i.JobId == effectiveJobId)
                    .MaxAsync(i => (int?)i.ItemId) ?? 0) + 1;

                // #860/#861: once the job has gone to a driver a removed line is flagged "not for
                // delivery" (it stays on the job and the app shows it) instead of deleted.
                var flagRemovals = await Context.TucJobs
                    .AnyAsync(j => (j.UcjbId == jobId || j.UcjbId == effectiveJobId) && j.UcjbMobileSend);

                var matched = MatchParcelsToLines(parcels, existing);
                var submittedLines = new TucJobItem[parcels.Count];

                for (var index = 0; index < parcels.Count; index++)
                {
                    var p = parcels[index];
                    var item = matched[index];
                    if (item == null)
                    {
                        Context.TucJobItems.Add(submittedLines[index] = new TucJobItem
                        {
                            JobId = effectiveJobId,
                            ChildJobId = childJobId,
                            Height = p.Height ?? 0,
                            Length = p.Length ?? 0,
                            Depth = p.Depth ?? 0,
                            Weight = p.Weight ?? 0,
                            Cubic = p.Cubic,
                            Notes = p.ItemName,
                            Barcode = p.Barcode,
                            Items = 1,
                            ItemId = nextItemId++
                        });
                        continue;
                    }

                    submittedLines[index] = item;
                    item.Height = p.Height ?? 0;
                    item.Length = p.Length ?? 0;
                    item.Depth = p.Depth ?? 0;
                    item.Weight = p.Weight ?? 0;
                    item.Cubic = p.Cubic;
                    item.Notes = p.ItemName;
                    item.Barcode = p.Barcode;
                    item.Items = 1;
                    item.ItemStatus = (byte)JobItemStatus.Active;
                }

                // A parent save also drops the stop jobs' own lines (scoped but not reusable above).
                // Lines already flagged are history and are kept either way.
                var removedItemIds = scoped.Except(matched.Where(i => i != null)).Where(IsActiveLine)
                    .Select(i => i.ItemId).ToList();

                // #1056: ItemID is the line's identity to the courier app, labels and APIs, so the
                // on-screen order is stored in SortOrder instead.
                var keptUnsubmitted = existing.Except(submittedLines)
                    .Where(i => flagRemovals || !IsActiveLine(i)).ToHashSet();
                var sortOrders = PlanSortOrder(submittedLines, existing, keptUnsubmitted);
                var existingSet = existing.ToHashSet();
                foreach (var (line, sortOrder) in sortOrders.Where(s => !existingSet.Contains(s.Line)))
                    line.SortOrder = sortOrder;
                if (changeNote != null)
                    await SaveNoteAsync(jobId, changeNote, saveChanges: false);
                await Context.SaveChangesAsync();
                var existingSortOrders = sortOrders
                    .Where(s => existingSet.Contains(s.Line) && s.Line.SortOrder != s.SortOrder).ToList();
                await WriteSortOrderAsync(effectiveJobId,
                    existingSortOrders.Select(s => (s.Line.ItemId, s.SortOrder)).ToList());

                // One set-based statement: RemoveRange/SaveChanges issues a DELETE per row, and the totals
                // trigger then fires per row (qty stepping 486 -> 1, a courier note + journal rows each time).
                if (removedItemIds.Count > 0)
                {
                    var removedLines = Context.TucJobItems
                        .Where(i => i.JobId == effectiveJobId && removedItemIds.Contains(i.ItemId));
                    if (flagRemovals)
                        await removedLines.ExecuteUpdateAsync(s => s
                            .SetProperty(i => i.ItemStatus, (byte?)JobItemStatus.NotForDelivery));
                    else
                        await removedLines.ExecuteDeleteAsync();
                }

                // Parent lines drive the family total; a stop job with its own lines is totalled on its
                // own, and falls back to the parent's total when it has none (mirrors the read mapping).
                var parentLines = Context.TucJobItems
                    .Where(i => i.JobId == effectiveJobId && i.ChildJobId == null && (i.ItemStatus ?? 0) == 0)
                    .Select(i => new ItemLine { Items = i.Items, Weight = i.Weight });

                if (childJobId == null)
                {
                    var (qty, weight) = await SumItemLinesAsync(parentLines);
                    await Context.TucJobs
                        .Where(j => (j.UcjbId == effectiveJobId || j.RootParentId == effectiveJobId) &&
                                    !Context.TucJobItems.Any(i => i.ChildJobId == j.UcjbId) &&
                                    (j.UcjbQty != qty || j.UcjbWeight != weight))
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(j => j.UcjbQty, qty)
                            .SetProperty(j => j.UcjbWeight, weight));
                }
                else
                {
                    var ownLines = Context.TucJobItems
                        .Where(i => i.JobId == effectiveJobId && i.ChildJobId == childJobId && (i.ItemStatus ?? 0) == 0)
                        .Select(i => new ItemLine { Items = i.Items, Weight = i.Weight });
                    var hasOwnLines = await Context.TucJobItems
                        .AnyAsync(i => i.JobId == effectiveJobId && i.ChildJobId == childJobId);
                    var (qty, weight) = await SumItemLinesAsync(hasOwnLines ? ownLines : parentLines);
                    await Context.TucJobs
                        .Where(j => j.UcjbId == jobId && (j.UcjbQty != qty || j.UcjbWeight != weight))
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(j => j.UcjbQty, qty)
                            .SetProperty(j => j.UcjbWeight, weight));
                }

                if (calculateDimsOncePerJob.HasValue)
                {
                    int? dimensionsType = calculateDimsOncePerJob.Value ? 2 : null;
                    var dimsJobs = childJobId == null
                        ? Context.TucJobs.Where(j => j.UcjbId == effectiveJobId || j.RootParentId == effectiveJobId)
                        : Context.TucJobs.Where(j => j.UcjbId == jobId);
                    await dimsJobs.ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.DimensionsType, dimensionsType));
                }

                await transaction.CommitAsync();

                // The context outlives this call and tracking queries return these instances as-is. Synced only
                // once committed, so a retried attempt still compares against the stored order.
                foreach (var (line, sortOrder) in existingSortOrders)
                {
                    var property = Context.Entry(line).Property(i => i.SortOrder);
                    property.CurrentValue = sortOrder;
                    property.OriginalValue = sortOrder;
                    property.IsModified = false;
                }
            });
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(BaseJobRepository),
                    nameof(UpdatePackagesForJobAsync)));
            throw;
        }
    }

    public async Task UpdateJobWeightAsync(int jobId, decimal weight)
    {
        var newWeight = (double)weight;

        if (await IsJobArchived(jobId))
        {
            await UpdateArchivedJobWeightAsync(jobId, weight);
            return;
        }

        if (await IsStopJob(jobId))
        {
            await Context.TucJobs
                .Where(j => j.UcjbId == jobId && j.UcjbWeight != newWeight)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UcjbWeight, newWeight));
            return;
        }

        var effectiveJobId = await Context.GetEffectiveJobIdAsync(jobId);
        await Context.TucJobs
            .Where(j => (j.UcjbId == effectiveJobId || j.RootParentId == effectiveJobId) && j.UcjbWeight != newWeight)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UcjbWeight, newWeight));
    }

    /// <summary>
    /// Updates or creates package/parcel items for a bulk job.
    /// </summary>
    /// <param name="bulkJobId">The bulk job ID to update packages for.</param>
    /// <param name="parcels">List of parcel dimensions to add or update.</param>
    /// <param name="calculateDimsOncePerJob"></param>
    public async Task UpdatePackagesForBulkJobAsync(int bulkJobId,
        IReadOnlyList<ParcelDimensions> parcels,
        bool? calculateDimsOncePerJob = null)
    {
        try
        {
            var effectiveJobId = await Context.GetEffectiveBulkJobIdAsync(bulkJobId);
            int? childJobId = effectiveJobId != bulkJobId ? bulkJobId : null;

            var strategy = Context.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var transaction = await Context.Database.BeginTransactionAsync();

                var before = await Context.TblBulkJobItems
                    .Where(i => i.JobId == effectiveJobId && i.ChildJobId == childJobId)
                    .Select(i => new PackageChangeNote.Line(i.Notes, i.Length, i.Depth, i.Height, i.Weight, i.Items))
                    .ToListAsync();
                var changeNote = PackageChangeNoteText(before, parcels);

                await Context.TblBulkJobItems
                    .Where(i => i.JobId == effectiveJobId &&
                                (childJobId == null || i.ChildJobId == childJobId))
                    .ExecuteDeleteAsync();

                if (parcels.Count > 0)
                {
                    var maxItemId = await Context.TblBulkJobItems
                        .Where(i => i.JobId == effectiveJobId)
                        .MaxAsync(i => (int?)i.ItemId) ?? 0;

                    var nextItemId = maxItemId + 1;

                    var newItems = parcels.Select(p => new TblBulkJobItem
                    {
                        JobId = effectiveJobId,
                        ChildJobId = childJobId,
                        Height = p.Height ?? 0,
                        Length = p.Length ?? 0,
                        Depth = p.Depth ?? 0,
                        Weight = p.Weight ?? 0,
                        Cubic = p.Cubic,
                        Notes = p.ItemName,
                        Barcode = p.Barcode,
                        Items = 1,
                        ItemId = nextItemId++
                    }).ToList();

                    await Context.TblBulkJobItems.AddRangeAsync(newItems);
                    await Context.SaveChangesAsync();
                }

                if (changeNote != null)
                    await SaveMultipleBulkNotesAsync([bulkJobId], changeNote);

                var parentLines = Context.TblBulkJobItems
                    .Where(i => i.JobId == effectiveJobId && i.ChildJobId == null)
                    .Select(i => new ItemLine { Items = i.Items, Weight = i.Weight });

                if (childJobId == null)
                {
                    var (qty, weight) = await SumItemLinesAsync(parentLines);
                    await Context.TblBulkJobs
                        .Where(j => (j.BulkJobId == effectiveJobId || j.RootParentId == effectiveJobId) &&
                                    !Context.TblBulkJobItems.Any(i => i.ChildJobId == j.BulkJobId))
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(j => j.Qty, qty)
                            .SetProperty(j => j.Weight, (decimal?)weight));
                }
                else
                {
                    var ownLines = Context.TblBulkJobItems
                        .Where(i => i.JobId == effectiveJobId && i.ChildJobId == childJobId)
                        .Select(i => new ItemLine { Items = i.Items, Weight = i.Weight });
                    var (qty, weight) = await SumItemLinesAsync(
                        await ownLines.AnyAsync() ? ownLines : parentLines);
                    await Context.TblBulkJobs
                        .Where(j => j.BulkJobId == bulkJobId)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(j => j.Qty, qty)
                            .SetProperty(j => j.Weight, (decimal?)weight));
                }

                if (calculateDimsOncePerJob.HasValue)
                {
                    int? dimensionsType = calculateDimsOncePerJob.Value ? 2 : null;
                    await Context.TblBulkJobs
                        .Where(j => j.BulkJobId == effectiveJobId || j.RootParentId == effectiveJobId)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(j => j.DimensionsType, dimensionsType));
                }

                await transaction.CommitAsync();
            });
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(BaseJobRepository),
                    nameof(UpdatePackagesForBulkJobAsync)));
            throw;
        }
    }

    public async Task AddPackagesToJobAsync(int effectiveJobId,
        List<TucJobItem> items)
    {
        var maxItemId = await Context.TucJobItems
            .Where(i => i.JobId == effectiveJobId)
            .MaxAsync(i => (int?)i.ItemId) ?? 0;

        for (var i = 0; i < items.Count; i++) items[i].ItemId = maxItemId + i + 1;

        await Context.TucJobItems.AddRangeAsync(items);
        await Context.SaveChangesAsync();

        foreach (var childJobId in items.Select(i => i.ChildJobId).Distinct())
        {
            var lines = Context.TucJobItems
                .Where(i => i.JobId == effectiveJobId && i.ChildJobId == childJobId && (i.ItemStatus ?? 0) == 0)
                .Select(i => new ItemLine { Items = i.Items, Weight = i.Weight });
            var (qty, weight) = await SumItemLinesAsync(lines);

            var jobs = childJobId == null
                ? Context.TucJobs.Where(j => (j.UcjbId == effectiveJobId || j.RootParentId == effectiveJobId) &&
                                             !Context.TucJobItems.Any(i => i.ChildJobId == j.UcjbId))
                : Context.TucJobs.Where(j => j.UcjbId == childJobId);
            await jobs.ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.UcjbQty, qty)
                .SetProperty(j => j.UcjbWeight, weight));
        }
    }

    /// <summary>
    /// Updates the notes field for a job.
    /// </summary>
    /// <param name="jobId">The job ID to update.</param>
    /// <param name="note">The new notes content.</param>
    public async Task UpdateJobNoteAsync(int jobId,
        string note)
    {
        try
        {
            Log.Information("Starting note update for job {JobId}", jobId);

            var rowsAffected = await Context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.UcjbNotes, note));

            if (rowsAffected == 0)
            {
                Log.Warning("Job {JobId} not found", jobId);
                throw new KeyNotFoundException($"Job with ID {jobId} not found");
            }

            Log.Information(
                "Successfully updated note for job {JobId}. New note length: {NewLength}",
                jobId,
                note.Length
            );
        }
        catch (KeyNotFoundException ex)
        {
            Log.Error(ex, "Job not found when updating note for job {JobId}", jobId);
            throw;
        }
        catch (DbUpdateException ex)
        {
            Log.Error(ex, "Database error occurred while updating note for job {JobId}", jobId);
            throw;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Unexpected error updating note for job {JobId}", jobId);
            throw;
        }
    }

    /// <summary>
    /// Updates the read status for a single live job. Ids with no <c>tucJob</c> row (archived or bulk
    /// rows) are ignored: the tracker's foreign key would reject them.
    /// </summary>
    /// <param name="jobId">The job ID.</param>
    /// <param name="hasBeenRead">Whether to mark as read or unread.</param>
    public async Task UpdateJobReadStatusAsync(int jobId,
        bool hasBeenRead)
    {
        try
        {
            var staffId = _infoService.GetStaffIdOrNull();
            var currentTenantTime = _clock.TenantNow;

            if (await UpdateExistingReadTrackerAsync(jobId, hasBeenRead, staffId, currentTenantTime))
            {
                return;
            }

            if (!await Context.TucJobs.AnyAsync(j => j.UcjbId == jobId))
            {
                return;
            }

            var tracker = new TucJobReadTracker
            {
                JobId = jobId,
                HasBeenRead = hasBeenRead,
                ReadByStaffId = staffId,
                ReadTimestamp = currentTenantTime
            };
            Context.TucJobReadTrackers.Add(tracker);

            try
            {
                await Context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // A concurrent request inserted the tracker first; update it instead.
                Context.Entry(tracker).State = EntityState.Detached;
                await UpdateExistingReadTrackerAsync(jobId, hasBeenRead, staffId, currentTenantTime);
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(UpdateJobReadStatusAsync)));
            throw;
        }
    }

    private async Task<bool> UpdateExistingReadTrackerAsync(int jobId, bool hasBeenRead, int? staffId,
        DateTime readTimestamp) =>
        await Context.TucJobReadTrackers
            .Where(t => t.JobId == jobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(t => t.HasBeenRead, hasBeenRead)
                .SetProperty(t => t.ReadTimestamp, readTimestamp)
                .SetProperty(t => t.ReadByStaffId, staffId)) > 0;

    private async Task<int> RepricePrebookWithReasonAsync(int prebookJobId, decimal newAmount, string reason)
    {
        var rowsChanged = 0;
        var attempt = 0;
        var strategy = Context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            if (attempt++ > 0)
            {
                foreach (var entry in Context.ChangeTracker.Entries<PrebookPricingReason>()
                             .Where(e => e.State == EntityState.Added).ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }

            await using var transaction = await Context.Database.BeginTransactionAsync();
            var amountBefore = await GetPricingAmountAsync(prebookJobId, archived: false, prebook: true);
            rowsChanged = await Context.TucJobBookings
                .Where(j => j.UcbkId == prebookJobId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.RatedManually, true)
                    .SetProperty(j => j.UcbkAmount, newAmount));
            if (rowsChanged > 0)
            {
                PricingJourney.StagePrebook(Context, _infoService.GetStaffIdOrNull(), prebookJobId,
                    "PricingChangeReason", FormatAmountJourneyValue(amountBefore), FormatAmountJourneyValue(newAmount),
                    reason);
                await Context.SaveChangesAsync();
            }

            await transaction.CommitAsync();
        });
        return rowsChanged;
    }

    /// <summary>
    /// Manually reprices a job with a new total price.
    /// </summary>
    /// <param name="data">Repricing data including job ID and new price.</param>
    public async Task SimpleRepriceJobManualAsync(SimpleRepriceJobModel data)
    {
        try
        {
            var rowsChanged = data switch
            {
                { IsBulk: true } => await Context.TblBulkJobs
                    .Where(j => j.BulkJobId == data.JobId)
                    .ExecuteUpdateAsync(s => s.SetProperty(j => j.Amount, data.NewPrice)),

                { IsPrebook: true } => await RepricePrebookWithReasonAsync(data.JobId, data.NewPrice, data.Reason),

                _ => await RepriceRegularOrArchivedJobAsync(data)
            };

            if (rowsChanged == 0)
            {
                throw new InvalidOperationException($"Job {data.JobId} not found");
            }

            if (data is { IsBulk: false, IsPrebook: false })
            {
                await SyncBreakdownLinesToChildAmountAsync(data.JobId, data.NewPrice);
            }
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(SimpleRepriceJobManualAsync)));
            throw;
        }
    }

    /// <summary>
    /// Reprices a job using a base amount and calculates the fuel surcharge.
    /// Uses the UTL_fncJob_RawBaseToAmount database function to calculate the total.
    /// </summary>
    /// <param name="data">Repricing data including job ID and base amount.</param>
    /// <returns>The calculated total including fuel surcharge.</returns>
    public async Task<decimal> RepriceJobWithBaseAmountAsync(RepriceJobWithBaseAmountModel data)
    {
        try
        {
            var totalAmount = await Context.TucJobs
                .Select(_ => DespatchContext.UTL_fncJob_RawBaseToAmount(data.JobId, data.BaseAmount))
                .FirstOrDefaultAsync() ?? 0m;

            if (data.IsPrebook)
            {
                var rowsChanged = await RepricePrebookWithReasonAsync(data.JobId, totalAmount, data.Reason);

                if (rowsChanged == 0)
                {
                    throw new InvalidOperationException($"Job booking {data.JobId} not found");
                }
            }
            else
            {
                await RepriceRegularOrArchivedWithReasonAsync(data, totalAmount);
                await SyncBreakdownLinesToChildAmountAsync(data.JobId, totalAmount);
            }

            return totalAmount;
        }
        catch (InvalidOperationException e)
        {
            Log.Error(e, "{Message}", ErrorMessageStringFormatter.FormatForLogging(e,
                nameof(JobRepository), nameof(RepriceJobWithBaseAmountAsync)));
            throw;
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(RepriceJobWithBaseAmountAsync)));
            throw;
        }
    }

    /// <summary>
    /// Assigns a courier to one or more jobs.
    /// </summary>
    /// <param name="jobIds">List of job IDs to assign.</param>
    /// <param name="courierId">The courier ID to assign.</param>
    public async Task AssignCourierToJobAsync(IReadOnlyList<int> jobIds, int courierId)
    {
        var rowsChanged = await AssignCourierToJobsAsync(jobIds, courierId);
        if (rowsChanged == 0)
        {
            throw new InvalidOperationException($"No records found for jobs: {string.Join(", ", jobIds)}");
        }
    }

    /// <summary>
    /// Auto-dispatches courier assignment to related child jobs based on parent job assignments.
    /// Only updates child jobs that have auto-dispatch enabled and no courier assigned.
    /// </summary>
    /// <param name="jobIds">List of parent job IDs whose courier assignments should cascade to children.</param>
    /// <param name="internalStatus">The internal status to set on child jobs.</param>
    public async Task AssignCourierToChildJobsAsync(IReadOnlyList<int> jobIds, InternalJobStatus internalStatus)
    {
        if (jobIds is null or { Count: 0 })
        {
            return;
        }

        var strategy = Context.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();

            try
            {
                var parentJobValues = await Context.TucJobs
                    .Where(parent => jobIds.Contains(parent.UcjbId) && parent.ParentId.HasValue)
                    .Select(parent => new
                    {
                        parent.ParentId,
                        parent.UcjbCourierId,
                        parent.UcjbDispId,
                        parent.UcjbDispTime,
                        parent.UcjbDispDate,
                        parent.UcjbStatus,
                        parent.UcjbDate
                    })
                    .ToListAsync();

                if (parentJobValues.Count == 0)
                {
                    return;
                }

                var parentIds = parentJobValues
                    .Where(p => p.ParentId.HasValue)
                    .Select(p => p.ParentId.Value)
                    .Distinct()
                    .ToList();

                var parentValuesByParentId = parentJobValues
                    .GroupBy(p => p.ParentId!.Value)
                    .ToDictionary(g => g.Key, g => g.OrderBy(p => p.UcjbDate).First());

                var childJobsToUpdate = await Context.TucJobs
                    .Where(child => parentIds.Contains(child.ParentId.Value)
                                    && child.UcjbCourierId == null
                                    && child.JobRelationshipType.AutoDespatchToOtherChildJobs == true
                                    && !child.UcjbVoid
                                    && !(child.UcjbStatus == InternationalHoldRules.OnHoldStatusId
                                         && (child.UcjbAmount == null || child.UcjbAmount == 0)
                                         && child.UcjbSpeedNavigation.InternationalService)
                                    && !jobIds.Contains(child.UcjbId))
                    .Select(child => new
                    {
                        child.UcjbId,
                        child.ParentId,
                        child.UcjbDate
                    })
                    .ToListAsync();

                var allChildIdsToUpdate = new List<(int childId, int parentId)>();

                foreach (var (parentId, parentValues) in parentValuesByParentId)
                {
                    var childIds = childJobsToUpdate
                        .Where(c => c.ParentId == parentId && c.UcjbDate.Date <= parentValues.UcjbDate.Date)
                        .Select(c => (c.UcjbId, parentId))
                        .ToList();

                    allChildIdsToUpdate.AddRange(childIds);
                }

                if (allChildIdsToUpdate.Count == 0)
                {
                    await transaction.CommitAsync();
                    return;
                }

                foreach (var (parentId, parentValues) in parentValuesByParentId)
                {
                    var childIdsForThisParent = allChildIdsToUpdate
                        .Where(x => x.parentId == parentId)
                        .Select(x => x.childId)
                        .ToList();

                    if (childIdsForThisParent.Count == 0)
                    {
                        continue;
                    }

                    await Context.TucJobs
                        .Where(j => childIdsForThisParent.Contains(j.UcjbId))
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(j => j.UcjbCourierId, parentValues.UcjbCourierId)
                            .SetProperty(j => j.UcjbDispId, parentValues.UcjbDispId)
                            .SetProperty(j => j.UcjbDispTime, parentValues.UcjbDispTime)
                            .SetProperty(j => j.UcjbDispDate, parentValues.UcjbDispDate)
                            .SetProperty(j => j.UcjbStatus, parentValues.UcjbStatus)
                            .SetProperty(j => j.InternalStatus, (int)internalStatus));
                }

                await transaction.CommitAsync();
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        });
    }


    public async Task<CreateMinimalTucJobResponse> CreateMinimalTucJobAsync(CreateMinimalTucJobInputModel data,
        CancellationToken cancellationToken = default) =>
        await createJobService.CreateJobAsync(data, cancellationToken);

    /// <summary>
    /// Applies the latest JobDeliveryJourney qty entry to TucJob.UcjbQty when it came from outside staff,
    /// then records a journey entry for the caller so the apply is auditable.
    /// </summary>
    public async Task<bool> ApplyWebQtyUpdateAsync(int jobId)
    {
        // Only the latest qty entry can be pending: once staff have changed or applied the qty, an older external
        // change is superseded and must not overwrite it.
        var pendingChange = await Context.JobDeliveryJourneys
            .Where(j => j.JobId == jobId && j.FieldName == "ucjbQty")
            .OrderByDescending(j => j.JourneyId)
            .FirstOrDefaultAsync();

        if (pendingChange == null ||
            pendingChange.UpdatedByType == nameof(DeliveryJourneyUpdatedByType.Staff) ||
            pendingChange.NewValue == null)
        {
            return false;
        }

        if (!short.TryParse(pendingChange.NewValue, out var newQty))
        {
            return false;
        }

        // A partner job is managed by the partner, so its qty is never changed from here.
        var job = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => new { j.UcjbQty, IsPartnerJob = j.PartnerJobGuid.HasValue })
            .FirstOrDefaultAsync();

        if (job == null || job.IsPartnerJob || job.UcjbQty == newQty)
        {
            return false;
        }

        var currentQty = job.UcjbQty;
        // Conditional on the qty just read, so a concurrent edit or a second concurrent apply is not overwritten or
        // audited twice.
        var rowsAffected = await Context.TucJobs
            .Where(j => j.UcjbId == jobId && j.UcjbQty == currentQty)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.UcjbQty, newQty));

        if (rowsAffected == 0)
        {
            return false;
        }

        var staffId = _infoService.GetStaffIdOrNull();
        await Context.JobDeliveryJourneys.AddAsync(new JobDeliveryJourney
        {
            JobId = jobId,
            ChangeType = nameof(DeliveryJourneyChangeType.JobUpdate),
            FieldName = "ucjbQty",
            OldValue = currentQty.ToString(),
            NewValue = newQty.ToString(),
            StaffId = staffId,
            UpdatedAt = DateTime.UtcNow,
            UpdatedByType = DeliveryJourneyUpdatedBy.TypeForStaffId(staffId)
        });
        await Context.SaveChangesAsync();

        return true;
    }

    /// <summary>
    /// Applies one batched Save & Close from the split-parent grid: revenue edits, share edits,
    /// and cost overrides, each checked against the §7.5 lock state before anything is written.
    /// One call to RewriteAllocationsForParentAsync at the end re-derives every downstream figure
    /// (leg ChargeAmount/CostAmount, header totals) — this method only ever touches the raw
    /// inputs (ChargeAmount, SharePercent, CostOverride).
    /// </summary>
    public async Task UpdateSplitPricingBreakdownAsync(UpdateSplitPricingBreakdownRequest request)
    {
        var strategy = Context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();

            var amountBefore = await GetLiveOrArchivedAmountAsync(request.JobId, request.IsArchived);
            if (!await ApplySplitPricingBreakdownAsync(request))
            {
                return;
            }

            var amountAfter = await GetLiveOrArchivedAmountAsync(request.JobId, request.IsArchived);
            StagePricingJourneyRow(request.JobId, request.IsArchived, "PricingChangeReason",
                FormatAmountJourneyValue(amountBefore), FormatAmountJourneyValue(amountAfter), request.Reason);

            await Context.SaveChangesAsync();
            await transaction.CommitAsync();
        });
    }

    private async Task<T> WithPricingReasonAsync<T>(int? jobId, bool archived, string reason, Func<Task<T>> change,
        bool prebook = false)
    {
        if (!jobId.HasValue)
        {
            return await change();
        }

        T result = default;
        var attempt = 0;
        var strategy = Context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            result = default;
            if (attempt++ > 0)
            {
                foreach (var entry in Context.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }

            await using var transaction = await Context.Database.BeginTransactionAsync();
            var targetId = prebook ? await Context.GetEffectiveJobBookingIdAsync(jobId.Value) : jobId.Value;
            if (targetId == 0)
            {
                targetId = jobId.Value;
            }

            var amountBefore = await GetPricingAmountAsync(targetId, archived, prebook);
            result = await change();
            var amountAfter = await GetPricingAmountAsync(targetId, archived, prebook);
            if ((result is bool applied && !applied) || (amountBefore is null && amountAfter is null))
            {
                await transaction.CommitAsync();
                return;
            }

            if (prebook)
            {
                PricingJourney.StagePrebook(Context, _infoService.GetStaffIdOrNull(), targetId, "PricingChangeReason",
                    FormatAmountJourneyValue(amountBefore), FormatAmountJourneyValue(amountAfter), reason);
            }
            else
            {
                StagePricingJourneyRow(targetId, archived, "PricingChangeReason",
                    FormatAmountJourneyValue(amountBefore), FormatAmountJourneyValue(amountAfter), reason);
            }

            await Context.SaveChangesAsync();
            await transaction.CommitAsync();
        });
        return result;
    }

    private async Task<decimal?> GetPricingAmountAsync(int jobId, bool archived, bool prebook) =>
        prebook
            ? await Context.TucJobBookings.Where(j => j.UcbkId == jobId).Select(j => j.UcbkAmount).FirstOrDefaultAsync()
            : await GetLiveOrArchivedAmountAsync(jobId, archived);

    private async Task<decimal?> GetLiveOrArchivedAmountAsync(int jobId, bool archived) =>
        archived
            ? await Context.TucJobArchives.Where(j => j.UcjbId == jobId).Select(j => (decimal?)j.UcjbAmount).FirstOrDefaultAsync()
            : await Context.TucJobs.Where(j => j.UcjbId == jobId).Select(j => (decimal?)j.UcjbAmount).FirstOrDefaultAsync();

    private async Task<bool> ApplySplitPricingBreakdownAsync(UpdateSplitPricingBreakdownRequest request)
    {
        var isArchived = request.IsArchived;
        if (!isArchived && !await IsLiveSplitParentAsync(request.JobId, isArchived: false))
        {
            throw new InvalidOperationException($"Job {request.JobId} is not a live split parent.");
        }

        var currentLegIds = isArchived
            ? await GetArchivedSplitLegIdsOrThrowAsync(request.JobId)
            : await Context.TucJobs
                .Where(j => j.ParentId == request.JobId && j.UcjbId != request.JobId && !j.UcjbVoid)
                .Select(j => j.UcjbId)
                .ToListAsync();

        if (request.ItemRevenues.Count == 0 && request.Allocations.Count == 0)
        {
            return false;
        }

        var lockState = await GetSplitPricingLockStateAsync(request.JobId);

        if (request.ItemRevenues.Count > 0 && lockState.RevenueLocked)
        {
            throw new InvalidOperationException(
                $"Job {request.JobId}'s revenue is locked: {lockState.RevenueLockReason}.");
        }

        if (request.Allocations.Any(a => a.SharePercent.HasValue) && lockState.ShareLocked)
        {
            throw new InvalidOperationException(
                $"Job {request.JobId}'s share is locked: {lockState.ShareLockReason}.");
        }

        foreach (var allocation in request.Allocations.Where(a => a.CostOverride.HasValue || a.ResetCostOverride))
        {
            var legLock = lockState.PerLegCostLocks.GetValueOrDefault(
                allocation.LegJobId, new SplitPricingLegCostLock(false, null));
            if (legLock.Locked)
            {
                throw new InvalidOperationException($"Leg {allocation.LegJobId}'s cost is locked: {legLock.Reason}.");
            }
        }

        foreach (var group in request.Allocations.Where(a => a.SharePercent.HasValue)
                     .GroupBy(a => a.PricingBreakdownId))
        {
            var legIdsInGroup = group.Select(a => a.LegJobId).ToList();
            if (legIdsInGroup.Count != currentLegIds.Count || legIdsInGroup.Except(currentLegIds).Any())
            {
                throw new ArgumentException(
                    $"Share update for item {group.Key} must include every current leg ({string.Join(",", currentLegIds)}).");
            }

            var total = group.Sum(a => a.SharePercent!.Value);
            if (Math.Abs(total - 100m) > 0.01m)
            {
                throw new ArgumentException($"Shares for item {group.Key} must sum to 100 (got {total}).");
            }
        }

        IReadOnlyDictionary<int, decimal> archivedFallbackShareByLeg = null;
        if (isArchived)
        {
            archivedFallbackShareByLeg = await GetArchivedLegAmountSharesAsync(currentLegIds);

            // Seed any missing item×leg allocation rows before the edits below look one up —
            // otherwise a share/cost-override edit targeting a leg with no row yet is silently
            // dropped instead of applied.
            await PricingBreakdownAllocation.RewriteArchivedAllocationsForParentAsync(
                Context, request.JobId, currentLegIds, archivedFallbackShareByLeg);
        }

        var renames = request.ItemRevenues.Where(r => r.Name is not null).ToList();
        if (renames.Count > 0)
        {
            var renamedIds = renames.Select(r => r.PricingBreakdownId).ToList();
            var currentNames = isArchived
                ? await Context.PricingBreakdownArchives
                    .Where(p => renamedIds.Contains(p.PricingBreakdownId))
                    .ToDictionaryAsync(p => p.PricingBreakdownId, p => p.ChargeName)
                : await Context.PricingBreakdowns
                    .Where(p => renamedIds.Contains(p.PricingBreakdownId))
                    .ToDictionaryAsync(p => p.PricingBreakdownId, p => p.ChargeName);

            foreach (var rename in renames)
            {
                var newName = rename.Name!.Trim();
                switch (newName.Length)
                {
                    case 0:
                        throw new ArgumentException($"Item {rename.PricingBreakdownId}'s name can't be blank.");
                    case > SplitPricingAllocator.MaxChargeNameLength:
                        throw new ArgumentException(
                            $"Item {rename.PricingBreakdownId}'s name can't be longer than {SplitPricingAllocator.MaxChargeNameLength} characters.");
                }

                if (!currentNames.TryGetValue(rename.PricingBreakdownId, out var currentName))
                {
                    continue;
                }

                var wasFuel = currentName.EndsWith("Fuel", StringComparison.OrdinalIgnoreCase);
                var willBeFuel = newName.EndsWith("Fuel", StringComparison.OrdinalIgnoreCase);
                if (wasFuel != willBeFuel)
                {
                    throw new ArgumentException(
                        $"Renaming \"{currentName}\" to \"{newName}\" would change whether it's treated as a fuel charge — keep or drop the \"Fuel\" suffix as its own rename.");
                }
            }
        }

        foreach (var itemRevenue in request.ItemRevenues)
        {
            var newName = itemRevenue.Name?.Trim();
            if (isArchived)
            {
                await Context.PricingBreakdownArchives
                    .Where(p => p.PricingBreakdownId == itemRevenue.PricingBreakdownId
                                && p.JobId == request.JobId && p.ChildJobId == null)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(p => p.ChargeAmount, itemRevenue.Revenue)
                        .SetProperty(p => p.ChargeName, p => newName ?? p.ChargeName));
            }
            else if (newName is not null)
            {
                await Context.PricingBreakdowns
                    .Where(p => p.PricingBreakdownId == itemRevenue.PricingBreakdownId
                                && p.JobId == request.JobId && p.ChildJobId == null)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(p => p.ChargeAmount, itemRevenue.Revenue)
                        .SetProperty(p => p.ChargeName, newName));
            }
            else
            {
                await Context.PricingBreakdowns
                    .Where(p => p.PricingBreakdownId == itemRevenue.PricingBreakdownId
                                && p.JobId == request.JobId && p.ChildJobId == null)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(p => p.ChargeAmount, itemRevenue.Revenue));
            }
        }

        if (request.Allocations.Count > 0 && isArchived)
        {
            var itemIds = request.Allocations.Select(a => a.PricingBreakdownId).Distinct().ToList();
            var parentItemIds = await Context.PricingBreakdownArchives
                .Where(p => p.JobId == request.JobId && p.ChildJobId == null && itemIds.Contains(p.PricingBreakdownId))
                .Select(p => p.PricingBreakdownId)
                .ToListAsync();
            var archiveRowsByKey = (await Context.PricingBreakdownAllocationArchives
                    .AsTracking()
                    .Where(a => parentItemIds.Contains(a.ParentPricingBreakdownId))
                    .ToListAsync())
                .ToDictionary(a => (a.ParentPricingBreakdownId, a.LegJobId));

            foreach (var update in request.Allocations)
            {
                if (!archiveRowsByKey.TryGetValue((update.PricingBreakdownId, update.LegJobId), out var row))
                {
                    continue;
                }

                if (update.SharePercent.HasValue)
                {
                    row.SharePercent = update.SharePercent.Value;
                }

                if (update.ResetCostOverride)
                {
                    row.CostOverride = null;
                }
                else if (update.CostOverride.HasValue)
                {
                    row.CostOverride = update.CostOverride.Value;
                }
            }

            await Context.SaveChangesAsync();
        }
        else if (request.Allocations.Count > 0)
        {
            var itemIds = request.Allocations.Select(a => a.PricingBreakdownId).Distinct().ToList();
            var allocationRows = await Context.PricingBreakdownAllocations
                .AsTracking()
                .Where(a => itemIds.Contains(a.ParentPricingBreakdownId))
                .ToListAsync();
            var allocationsByKey = allocationRows.ToDictionary(a => (a.ParentPricingBreakdownId, a.LegJobId));

            foreach (var update in request.Allocations)
            {
                if (!allocationsByKey.TryGetValue((update.PricingBreakdownId, update.LegJobId), out var row))
                {
                    continue;
                }

                if (update.SharePercent.HasValue)
                {
                    row.SharePercent = update.SharePercent.Value;
                }

                if (update.ResetCostOverride)
                {
                    row.CostOverride = null;
                }
                else if (update.CostOverride.HasValue)
                {
                    row.CostOverride = update.CostOverride.Value;
                }
            }

            await Context.SaveChangesAsync();
        }

        if (isArchived)
        {
            await PricingBreakdownAllocation.RewriteArchivedAllocationsForParentAsync(
                Context, request.JobId, currentLegIds, archivedFallbackShareByLeg);
        }
        else
        {
            await PricingBreakdownAllocation.RewriteAllocationsForParentAsync(Context, request.JobId);
        }

        await SetSplitParentAmountFromItemsAsync(request.JobId, isArchived);
        return true;
    }

    public async Task<SwapPodJob> GetSwapPodJobAsync(string jobNumber) =>
        await Context.TucJobs
            .Where(j => j.UcjbNumber == jobNumber && !j.UcjbVoid)
            .OrderByDescending(j => j.UcjbId)
            .Select(j => new SwapPodJob(j.UcjbId, j.UcjbNumber, j.UcjbJobDone, j.UcjbComplTime))
            .FirstOrDefaultAsync();

    public async Task<IReadOnlyList<SwapPodCandidate>> SearchSwapPodCandidatesAsync(
        string term, int? statusId, string customer, DateTime? date, string excludeJobNumber)
    {
        var query = Context.TucJobs.Where(j => !j.UcjbVoid);

        if (!string.IsNullOrWhiteSpace(excludeJobNumber))
        {
            query = query.Where(j => j.UcjbNumber != excludeJobNumber);
        }

        if (!string.IsNullOrWhiteSpace(term))
        {
            var t = term.Trim();
            query = query.Where(j => j.UcjbNumber.Contains(t));
        }

        if (statusId.HasValue)
        {
            query = query.Where(j => j.UcjbStatus == statusId);
        }

        if (!string.IsNullOrWhiteSpace(customer))
        {
            var c = customer.Trim();
            query = query.Where(j => j.UcjbClient.UcclName.Contains(c));
        }

        if (date.HasValue)
        {
            var from = date.Value.Date;
            var to = from.AddDays(1);
            query = query.Where(j => j.UcjbDate >= from && j.UcjbDate < to);
        }

        var rows = await query
            .OrderByDescending(j => j.UcjbDate)
            .ThenByDescending(j => j.UcjbId)
            .Take(20)
            .Select(j => new
            {
                j.UcjbId,
                j.UcjbNumber,
                j.UcjbStatus,
                StatusName = j.UcjbStatusNavigation.UcjsName,
                Customer = j.UcjbClient.UcclName,
                From = j.UcjbFromNavigation.UcsuName,
                To = j.UcjbToNavigation.UcsuName,
                CourierName = j.UcjbCourier.UccrName,
                CourierSurname = j.UcjbCourier.UccrSurname,
                j.UcjbDate,
                j.UcjbJobDone
            })
            .ToListAsync();

        return rows.Select(r => new SwapPodCandidate(
                r.UcjbId, r.UcjbNumber, r.UcjbStatus, r.StatusName, r.Customer, r.From, r.To,
                string.Join(' ', new[] { r.CourierName, r.CourierSurname }.Where(n => !string.IsNullOrWhiteSpace(n))),
                r.UcjbDate, r.UcjbJobDone))
            .ToList();
    }

    public async Task<decimal> GetJobAmountAsync(int jobId, bool isBooking)
    {
        if (isBooking)
        {
            return await Context.TucJobBookings
                .Where(j => j.UcbkId == jobId)
                .Select(j => j.UcbkAmount ?? 0)
                .FirstOrDefaultAsync();
        }

        return await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => j.UcjbAmount ?? 0)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Retrieves a bulk job and its related family jobs (parent and siblings).
    /// </summary>
    /// <param name="bulkJobId">The bulk job ID to retrieve.</param>
    /// <returns>View model containing the main job and related jobs in the family.</returns>
    public async Task<JobGroupViewModel> GetBulkJobDetailAsync(int bulkJobId)
    {
        try
        {
            var parentIdQuery = await Context.TblBulkJobs
                .Where(j => j.BulkJobId == bulkJobId)
                .Select(BulkJobFamily.RootIdOf)
                .FirstOrDefaultAsync();

            if (parentIdQuery == 0)
            {
                return new JobGroupViewModel
                {
                    Job = null,
                    RelatedJobs = []
                };
            }

            var familyRootId = parentIdQuery;

            var allJobs = await Context.TblBulkJobs
                .Where(BulkJobFamily.MemberOf(familyRootId))
                .Select(JobMappings.BulkJobMapping)
                .TagWith("GetBulkJobDetail - Family")
                .ToListAsync();

            var mainBulkJob = allJobs.FirstOrDefault(j => j.Id == bulkJobId);
            var relatedJobs = allJobs.Where(j => j.Id != bulkJobId).ToList();

            return new JobGroupViewModel
            {
                Job = mainBulkJob,
                RelatedJobs = relatedJobs
            };
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository), nameof(GetBulkJobDetailAsync)));
            throw;
        }
    }

    /// <summary>
    /// Retrieves detailed dispatch information for a bulk job including addresses, speed, and status.
    /// </summary>
    /// <param name="bulkJobId">The bulk job ID to retrieve.</param>
    /// <returns>Dispatch job view model with full job details.</returns>
    public async Task<DispatchJobViewModel> GetBulkDispatchJobDetailAsync(int bulkJobId)
    {

        var bulkJob = await JoinBulkJobLookups(Context.TblBulkJobs.Where(j => j.BulkJobId == bulkJobId))
            .Select(ToBulkDispatchJob())
            .FirstOrDefaultAsync();

        return bulkJob;
    }

    /// <summary>
    /// Searches bulk jobs with filtering by date, client, courier, speed, and wildcard text.
    /// </summary>
    /// <param name="data">Search parameters including date range, filters, and pagination.</param>
    /// <param name="cancellationToken"></param>
    /// <returns>Paginated search results with bulk job details.</returns>
    public async Task<JobSearchResult> BulkSearchAsync(PodSearchRequest data,
        CancellationToken cancellationToken = default)
    {
        var jobSearch = (data.Job ?? string.Empty).Trim().ToLower();

        var bulkJobRows = data is { BulkJobIdSet: false, WildSet: true }
            ? Context.TblBulkJobs.Where(JobWildcardSearch.BulkJobMatches($"%{data.Wild}%"))
            : Context.TblBulkJobs;

        var query = JoinBulkJobLookups(bulkJobRows.Where(j =>
                !Context.TucJobs.Any(tj => tj.UcjbId == j.JobId && tj.RouteId != null)
                && (
                    data.BulkJobIdSet
                        ? j.BulkJobId == data.BulkJobId
                        : j.BookDate.Date >= data.FromDate.Date
                          && j.BookDate.Date <= data.ToDate.Date
                          && (!data.ClientSet || data.ClientIds.Contains(j.ClientId))
                          && (!data.CourierSet || (j.CourierId.HasValue && data.CourierIds.Contains(j.CourierId.Value)))
                          && (!data.SpeedSet || data.SpeedIds.Contains(j.Speed))
                          && (!data.JobSet || EF.Functions.Like(j.JobNumber.ToLower(), $"%{jobSearch}%"))
                )))
            .OrderBy(r => r.Job.BookDate)
            .ThenBy(r => r.Job.BookTime)
            .ThenBy(r => r.Job.JobId)
            .ThenBy(r => r.Job.BulkJobId)
            .Select(ToBulkDispatchJob());

        const int maxBulkSearchRows = 5000;
        var allResults = await query
            .Take(maxBulkSearchRows)
            .ToListAsync(cancellationToken);

        var distinctResults = allResults
            .Distinct(new DispatchJobViewModelComparer())
            .ToList();

        var totalCount = distinctResults.Count;

        var page = data.Page ?? 0;
        var pageSize = data.PageSize ?? 50;

        var bulkJobs = distinctResults
            .Skip(page * pageSize)
            .Take(pageSize)
            .ToList();

        foreach (var bulkJob in bulkJobs)
        {
            bulkJob.AngularId = Guid.NewGuid();
        }

        var hasMore = (page + 1) * pageSize < totalCount;

        return new JobSearchResult
        {
            Jobs = bulkJobs,
            TotalCount = totalCount,
            HasMore = hasMore,
            StatusCounts = JobListStatusCounts.FromJobs(distinctResults)
        };
    }

    private sealed class BulkJobRow
    {
        public TblBulkJob Job { get; init; }
        public TblCourier Courier { get; init; }
        public TucJobType Speed { get; init; }
        public TucJobStatus Status { get; init; }
        public TucJobReadTracker ReadTracker { get; init; }
        public VehicleSize VehicleSize { get; init; }
        public TucClient Client { get; init; }
    }

    private IQueryable<BulkJobRow> JoinBulkJobLookups(IQueryable<TblBulkJob> bulkJobs) =>
        from j in bulkJobs
        join c in Context.TblCouriers on j.CourierId equals c.CourierId into courierJoin
        from courier in courierJoin.DefaultIfEmpty()
        join t in Context.TucJobTypes on j.Speed equals t.UcjtId into speedJoin
        from speed in speedJoin.DefaultIfEmpty()
        join s in Context.TucJobStatuses on j.JobStatus equals s.UcjsId into statusJoin
        from status in statusJoin.DefaultIfEmpty()
        join rt in Context.TucJobReadTrackers on j.JobId equals rt.JobId into rtJoin
        from readTracker in rtJoin.DefaultIfEmpty()
        join vs in Context.VehicleSizes on j.Size equals vs.VehicleSizeId into vsJoin
        from vehicleSize in vsJoin.DefaultIfEmpty()
        join cl in Context.TucClients on j.ClientId equals cl.UcclId into clientJoin
        from client in clientJoin.DefaultIfEmpty()
        select new BulkJobRow
        {
            Job = j,
            Courier = courier,
            Speed = speed,
            Status = status,
            ReadTracker = readTracker,
            VehicleSize = vehicleSize,
            Client = client
        };

    private static Expression<Func<BulkJobRow, DispatchJobViewModel>> ToBulkDispatchJob() =>
        r => new DispatchJobViewModel
        {
            Id = r.Job.BulkJobId,
            LinkedJobId = r.Job.JobId,
            HasBeenRead = r.ReadTracker != null && r.ReadTracker.HasBeenRead,
            IsParentOrSingle = !r.Job.ParentId.HasValue || r.Job.ParentId == r.Job.JobId,
            ParentId = r.Job.ParentId,

            IsFlightJob = r.Speed != null
                          && r.Speed.Grouping != null
                          && (r.Speed.Grouping.GroupingName == SpeedGroupingNames.Flight || r.Speed.Grouping.GroupingName == SpeedGroupingNames.NationwideFlight),
            IsAgentJob = r.Speed != null
                         && r.Speed.Grouping != null
                         && (r.Speed.Grouping.GroupingName == SpeedGroupingNames.Agent
                             || r.Speed.Grouping.GroupingName == SpeedGroupingNames.NationwideAgent),

            Vehicle = r.VehicleSize != null
                ? new Suggestion
                {
                    Id = r.VehicleSize.VehicleSizeId,
                    Text = r.VehicleSize.VehicleName
                }
                : null,

            Time = r.Job.BookTime,
            ClientId = r.Job.ClientId,
            Client = r.Job.ClientCode,
            ClientName = r.Client != null ? r.Client.UcclName : string.Empty,
            PickupAddress = new AddressViewModel
            {
                AddressLine1 = r.Job.PickupAddressLine1,
                AddressLine2 = r.Job.PickupAddressLine2,
                AddressLine3 = r.Job.PickupAddressLine3,
                AddressLine4 = r.Job.PickupAddressLine4,
                AddressLine5 = r.Job.PickupAddressLine5,
                AddressLine6 = r.Job.PickupAddressLine6,
                AddressLine7 = r.Job.PickupAddressLine7,
                AddressLine8 = r.Job.PickupAddressLine8,
                Latitude = !string.IsNullOrEmpty(r.Job.PickUpLatitude)
                    ? decimal.Parse(r.Job.PickUpLatitude)
                    : null,
                Longitude = !string.IsNullOrEmpty(r.Job.PickUpLongitude)
                    ? decimal.Parse(r.Job.PickUpLongitude)
                    : null
            },
            DeliveryAddress = new AddressViewModel
            {
                AddressLine1 = r.Job.DeliveryAddressLine1,
                AddressLine2 = r.Job.DeliveryAddressLine2,
                AddressLine3 = r.Job.DeliveryAddressLine3,
                AddressLine4 = r.Job.DeliveryAddressLine4,
                AddressLine5 = r.Job.DeliveryAddressLine5,
                AddressLine6 = r.Job.DeliveryAddressLine6,
                AddressLine7 = r.Job.DeliveryAddressLine7,
                AddressLine8 = r.Job.DeliveryAddressLine8,
                Latitude = !string.IsNullOrEmpty(r.Job.DeliveryLatitude)
                    ? decimal.Parse(r.Job.DeliveryLatitude)
                    : null,
                Longitude = !string.IsNullOrEmpty(r.Job.DeliveryLongitude)
                    ? decimal.Parse(r.Job.DeliveryLongitude)
                    : null
            },
            JobNo = r.Job.JobNumber,
            Courier = r.Courier != null ? r.Courier.Code : null,
            StatusId = r.Job.JobStatus,
            Status = r.Status != null ? r.Status.UcjsCode : null,
            StatusName = r.Status != null ? r.Status.UcjsName : null,
            Void = r.Job.Void,
            Released = r.Job.Done,
            Done = r.Job.Job != null && r.Job.Job.UcjbJobDone,
            CompletedTime = r.Job.Job != null ? r.Job.Job.UcjbComplTime : null,
            Speed = r.Speed != null ? r.Speed.ShortName : null,
            SpeedId = r.Job.Speed,
            Booked = new DateTime(
                r.Job.BookDate.Year,
                r.Job.BookDate.Month,
                r.Job.BookDate.Day,
                r.Job.BookTime.Hour,
                r.Job.BookTime.Minute,
                r.Job.BookTime.Second
            ),
            IsBulkJob = true
        };

    /// <summary>
    /// Retrieves job data for CSV/Excel download with full details including addresses, pricing, and courier info.
    /// Uses the same query logic as PodSearchAsync to ensure consistent results between search and download.
    /// Queries both live (TucJobs) and archived (TucJobArchives) tables in parallel.
    /// </summary>
    /// <param name="courierIds">Optional filter by courier IDs.</param>
    /// <param name="speedIds">Optional filter by speed IDs.</param>
    /// <param name="wild">Wildcard search text.</param>
    /// <param name="job">Job number search text.</param>
    /// <param name="fromDate">Start date filter.</param>
    /// <param name="toDate">End date filter.</param>
    /// <param name="clientIds">Optional filter by client IDs.</param>
    /// <param name="jobId"></param>
    /// <returns>List of job models formatted for download export.</returns>
    public Task<IReadOnlyList<JobDownloadModel>> PodSearchDownloadAsync(
        IReadOnlyList<int> courierIds,
        IReadOnlyList<int> speedIds,
        string wild,
        string job,
        DateTime fromDate,
        DateTime toDate,
        IReadOnlyList<int> clientIds,
        int? jobId = null) =>
        PodSearchDownloadAsync(courierIds, speedIds, wild, job, fromDate, toDate, clientIds, jobId, JobWildcardColumns.All);

    /// <param name="wildColumns">Which data classes the <paramref name="wild"/> term may match inside (agents hold a subset).</param>
    public async Task<IReadOnlyList<JobDownloadModel>> PodSearchDownloadAsync(
        IReadOnlyList<int> courierIds,
        IReadOnlyList<int> speedIds,
        string wild,
        string job,
        DateTime fromDate,
        DateTime toDate,
        IReadOnlyList<int> clientIds,
        int? jobId,
        JobWildcardColumns wildColumns
    )
    {
        var fromDateOnly = fromDate.Date;
        var toDateOnly = toDate.Date;

        var jobSearch = $"%{job.Trim()}%";
        var wildSearch = $"%{wild}%";

        var clientSet = clientIds is { Count: > 0 };
        var courierSet = courierIds is { Count: > 0 };
        var speedSet = speedIds is { Count: > 0 };
        var jobSet = !string.IsNullOrEmpty(job);
        var jobIdSet = jobId.HasValue;
        var wildSet = !string.IsNullOrEmpty(wild);

        await using var liveJobsContext = await _contextFactory.CreateDbContextAsync();
        await using var archivedJobsContext = await _contextFactory.CreateDbContextAsync();

        liveJobsContext.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        archivedJobsContext.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

        IQueryable<TucJob> liveJobsQuery;
        IQueryable<TucJobArchive> archivedJobsQuery;

        if (jobIdSet)
        {
            liveJobsQuery = liveJobsContext.TucJobs
                .Where(j => j.UcjbId == jobId);

            archivedJobsQuery = archivedJobsContext.TucJobArchives
                .Where(j => j.UcjbId == jobId);
        }
        else
        {
            liveJobsQuery = liveJobsContext.TucJobs
                .Where(j =>
                    j.UcjbDate.Date >= fromDateOnly
                    && j.UcjbDate.Date <= toDateOnly
                    && (!clientSet || (j.UcjbClientId.HasValue && clientIds.Contains(j.UcjbClientId.Value)))
                    && (!courierSet || (j.UcjbCourierId.HasValue && courierIds.Contains(j.UcjbCourierId.Value)))
                    && (!speedSet || (j.UcjbSpeed.HasValue && speedIds.Contains(j.UcjbSpeed.Value)))
                    && (!jobSet || EF.Functions.Like(j.UcjbNumber, jobSearch))
                );

            archivedJobsQuery = archivedJobsContext.TucJobArchives
                .Where(j =>
                    j.UcjbDate.HasValue
                    && j.UcjbDate.Value.Date >= fromDateOnly
                    && j.UcjbDate.Value.Date <= toDateOnly
                    && (!clientSet || (j.UcjbClientId.HasValue && clientIds.Contains(j.UcjbClientId.Value)))
                    && (!courierSet || (j.UcjbCourierId.HasValue && courierIds.Contains(j.UcjbCourierId.Value)))
                    && (!speedSet || (j.UcjbSpeed.HasValue && speedIds.Contains(j.UcjbSpeed.Value)))
                    && (!jobSet || EF.Functions.Like(j.UcjbNumber, jobSearch))
                );
        }

        if (!jobIdSet && wildSet)
        {
            liveJobsQuery = liveJobsQuery.Where(JobWildcardSearch.LiveJobMatches(wildSearch, wildColumns));
            archivedJobsQuery = archivedJobsQuery.Where(JobWildcardSearch.ArchivedJobMatches(wildSearch, wildColumns));
        }

        archivedJobsQuery = ExcludeLiveDuplicates(archivedJobsQuery, archivedJobsContext.TucJobs);

        const int maxExportRowsPerSource = 50000;

        var liveJobsTask = liveJobsQuery
            .OrderBy(j => j.UcjbNumber)
            .Take(maxExportRowsPerSource)
            .Select(JobMappings.LiveJobDownloadMapping)
            .TagWith("PodSearchDownload - Live Jobs")
            .ToListAsync();

        var cappedArchivedJobsQuery = archivedJobsQuery
            .OrderBy(j => j.UcjbNumber)
            .Take(maxExportRowsPerSource);

        var archivedJobsTask = cappedArchivedJobsQuery
            .Select(JobMappings.ArchivedJobDownloadMapping)
            .TagWith("PodSearchDownload - Archived Jobs")
            .ToListAsync();

        await Task.WhenAll(liveJobsTask, archivedJobsTask);

        var archivedCubicByJobId = await archivedJobsContext.TucJobItemsArchives
            .Where(i => cappedArchivedJobsQuery.Any(j => j.UcjbId == i.JobId))
            .GroupBy(i => i.JobId)
            .Select(g => new { JobId = g.Key, Cubic = g.Sum(i => i.Cubic) })
            .TagWith("PodSearchDownload - Archived Job Cubic")
            .ToDictionaryAsync(x => x.JobId, x => x.Cubic);

        var allJobs = (await liveJobsTask)
            .Concat(await archivedJobsTask)
            .OrderBy(j => j.JobNumber)
            .ToList();

        var tenantTimeZone = _infoService.GetTenantTimeZone();

        // A network partner never sees tenant revenue or the tenant's cost-side fields in an
        // export they keep. Amount/Fuel become their own pay; the tenant-only columns go null
        // rather than duplicating it under a different name.
        var isNetworkPartner = liveJobsContext.CurrentIsNetworkPartner;

        var voidStatusName = await GetVoidStatusNameAsync(liveJobsContext);
        return
        [
            .. allJobs.Select(j => new JobDownloadModel
            {
                Id = j.Id,
                ParentId = j.ParentId,
                JobNumber = j.JobNumber,
                BookDate = j.BookDate,
                Amount = isNetworkPartner ? j.CourierPayment ?? 0 : j.Amount,
                Fuel = isNetworkPartner ? j.CourierFuel ?? 0 : j.Fuel,
                Ppd = isNetworkPartner ? null : j.Ppd,
                CourierPayment = isNetworkPartner ? null : j.CourierPayment,
                CourierFuel = isNetworkPartner ? null : j.CourierFuel,
                CourierBonus = isNetworkPartner ? null : j.CourierBonus,
                Quantity = j.Quantity,
                Weight = j.Weight,
                Size = j.Size,
                Cubic = j.IsArchived ? archivedCubicByJobId.GetValueOrDefault(j.Id) : j.Cubic,
                PickupAddressLine1 = j.PickupAddressLine1,
                PickupAddressLine2 = j.PickupAddressLine2,
                PickupAddressLine3 = j.PickupAddressLine3,
                PickupAddressLine4 = j.PickupAddressLine4,
                PickupAddressLine5 = j.PickupAddressLine5,
                PickupAddressLine6 = j.PickupAddressLine6,
                PickupAddressLine7 = j.PickupAddressLine7,
                PickupAddressLine8 = j.PickupAddressLine8,
                DeliveryAddressLine1 = j.DeliveryAddressLine1,
                DeliveryAddressLine2 = j.DeliveryAddressLine2,
                DeliveryAddressLine3 = j.DeliveryAddressLine3,
                DeliveryAddressLine4 = j.DeliveryAddressLine4,
                DeliveryAddressLine5 = j.DeliveryAddressLine5,
                DeliveryAddressLine6 = j.DeliveryAddressLine6,
                DeliveryAddressLine7 = j.DeliveryAddressLine7,
                DeliveryAddressLine8 = j.DeliveryAddressLine8,
                ClientReferenceA = j.ClientReferenceA,
                ClientReferenceB = j.ClientReferenceB,
                ClientReferenceC = j.ClientReferenceC,
                CustomerName = j.CustomerName,
                PickedUpDate = j.PickedUpDate.HasValue
                    ? TimeZoneHelper.SetDateTimeWithTimeZone(j.PickedUpDate.Value, tenantTimeZone).DateTime
                    : j.PickedUpDate,
                DeliveredDate = j.DeliveredDate.HasValue
                    ? TimeZoneHelper.SetDateTimeWithTimeZone(j.DeliveredDate.Value, tenantTimeZone).DateTime
                    : j.DeliveredDate,
                AgentAirlineName = j.AgentAirlineName,
                AWB = j.AWB,
                StatusName = j.Void ? voidStatusName : j.StatusName,
                InvoiceNumber = j.InvoiceNumber,
                InvoiceDate = j.InvoiceDate,
                IsArchived = j.IsArchived,
                LoggedInContact = j.LoggedInContact,
                RawBaseAmount = isNetworkPartner ? null : j.RawBaseAmount,
                CourierCode = j.CourierCode,
                Void = j.Void,
                OurReference = j.OurReference,
                Speed = j.Speed,
                Notes = j.Notes
            })
        ];
    }

    /// <summary>
    /// Retrieves performance and spend report data for multiple clients.
    /// </summary>
    public async Task<IReadOnlyList<PerformanceSpendReportModel>> GetClientJobsReportDataAsync(
        [FromQuery] ClientJobsReportRequest request)
    {
        var startDate = request.StartDate.Date;
        var endDate = request.EndDate.Date;
        var clientIds = request.ClientIds;

        try
        {
            var query =
                from j in Context.TucJobArchives
                join jt0 in Context.TucJobTypes on j.UcjbSpeed equals jt0.UcjtId into jtJoin
                from jt in jtJoin.DefaultIfEmpty()
                join ajt0 in Context.TucJobTypes on j.AcceptedJobTypeId equals ajt0.UcjtId into ajtJoin
                from ajt in ajtJoin.DefaultIfEmpty()
                join sf0 in Context.TucSuburbs on j.UcjbFrom equals sf0.UcsuId into sfJoin
                from sfrom in sfJoin.DefaultIfEmpty()
                join st0 in Context.TucSuburbs on j.UcjbTo equals st0.UcsuId into stJoin
                from sto in stJoin.DefaultIfEmpty()
                join ad0 in Context.TucJobAddressDeatils on j.UcjbId equals ad0.JobId into adJoin
                from ad in adJoin.DefaultIfEmpty()
                join cl0 in Context.TucClients on j.UcjbClientId equals cl0.UcclId into clJoin
                from cl in clJoin.DefaultIfEmpty()
                join cr0 in Context.TucCouriers on j.UcjbCourierId equals cr0.UccrId into crJoin
                from cr in crJoin.DefaultIfEmpty()
                join jrt0 in Context.TblJobRelationshipTypes
                    on j.JobRelationshipTypeId equals jrt0.JobRelationshipTypeId into jrtJoin
                from jrt in jrtJoin.DefaultIfEmpty()
                where j.UcjbDate >= startDate
                      && j.UcjbDate <= endDate
                      && (j.JobRelationshipTypeId == null || jrt.DisplayStatement)
                      && clientIds.Contains(j.UcjbClientId ?? 0)
                      && !j.UcjbVoid
                      && j.UcjbJobDone
                select new ClientJobsReportRow
                {
                    JobNumber = j.UcjbNumber,
                    JobType = (int?)j.UcjbType,
                    Date = j.UcjbDate,
                    Booked = j.UcjbTime,
                    BookedBy = j.UcjbContact,
                    PickedUpTime = j.PickUpTime,
                    Delivered = j.UcjbComplTime,
                    JobTypeDescription = jt != null ? jt.UcjtDescription : null,
                    Minutes = jt != null ? jt.Minutes : null,
                    PodName = j.UcjbPodname,
                    FromSuburb = sfrom != null ? sfrom.UcsuName : null,
                    FromPostcode = sfrom != null ? sfrom.PostCode : null,
                    ToSuburb = sto != null ? sto.UcsuName : null,
                    ToPostcode = sto != null ? sto.PostCode : null,
                    ToSuburbFromAddress = ad != null ? ad.ToSuburb : null,
                    FromAddr = j.UcjbFromAddr,
                    ToAddr = j.UcjbToAddr,
                    CourierId = j.UcjbCourierId,
                    LatePickup = j.UcjbLatePick == 1,
                    LateDelivery = j.UcjbLateDel == 1,
                    ClientLegalName = cl != null ? cl.UcclLegalName : null,
                    Speed = jt != null ? jt.UcjtName : null,
                    AcceptedSpeed = ajt != null ? ajt.UcjtName : null,
                    Notes = j.NoteArchives.Where(n => n.NoteTypeId == (int)NoteType.PickupNotes).OrderBy(n => n.NoteId).Select(n => n.NoteText).FirstOrDefault(),
                    Amount = j.UcjbAmount,
                    RefA = j.UcjbClientRefa,
                    RefB = j.UcjbClientRefb,
                    OurRef = j.UcjbOurRef,
                    Weight = (decimal?)j.UcjbWeight,
                    Size = j.UcjbSize,
                    Quantity = j.UcjbQty,
                    Year = j.UcjbYear,
                    Month = j.UcjbMonth,
                    CourierCode = cr != null ? cr.Code : null,
                    CourierName = cr != null ? cr.UccrName : null,
                    InvoiceNo = j.UcjbInvoiceNo,
                    Locked = j.UcjbLocked == 1,
                    ClientId = j.UcjbClientId,
                    ClientNote = cl != null ? cl.UcclNote : null,
                    RawBaseAmount = j.RawBaseAmount,
                    FuelSurchargeAmount = j.FuelSurchargeAmount
                };

            var ordered = query
                .OrderBy(r =>
                    r.JobTypeDescription == "15 Minute" ? 1 :
                    r.JobTypeDescription == "30 Minute" ? 2 :
                    r.JobTypeDescription == "45 Minute" ? 3 :
                    r.JobTypeDescription == "1 Hour" ? 4 :
                    r.JobTypeDescription == "75 Minute" ? 5 :
                    r.JobTypeDescription == "90 Minute" ? 6 :
                    r.JobTypeDescription == "2 Hour" ? 7 :
                    r.JobTypeDescription == "3 Hour" ? 8 :
                    r.JobTypeDescription == "Baggage" ? 10 :
                    r.JobTypeDescription == "Truck Super" ? 11 :
                    r.JobTypeDescription == "Truck Express" ? 12 :
                    r.JobTypeDescription == "Truck Standard" ? 13 :
                    r.JobTypeDescription == "Truck Economy" ? 14 :
                    100)
                .ThenBy(r => r.Date)
                .ThenBy(r => r.Booked)
                .ThenBy(r => r.CourierId)
                .ThenBy(r => r.Minutes);

            var rows = await ordered.ToListAsync();
            return rows.ConvertAll(MapToPerformanceSpendReportModel);
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(GetClientJobsReportDataAsync)));
            throw;
        }
    }

    /// <summary>
    /// Retrieves a courier's current work: non-void jobs dated on or before
    /// <paramref name="endDate"/>'s day (today plus overdue past jobs). Done/completed jobs are
    /// included but bounded below by <paramref name="startDate"/> so the panel's "Done" tab has
    /// data without returning the courier's entire completion history.
    /// </summary>
    /// <param name="courierId">The courier ID to filter by.</param>
    /// <param name="startDate">Lower bound for done jobs only; undelivered jobs are unbounded below
    /// because current work intentionally includes overdue jobs from earlier days.</param>
    /// <param name="endDate">Upper bound of the window (its calendar day is fully included).</param>
    /// <returns>Search result with jobs and map items for the courier.</returns>
    public async Task<JobSearchResult> CurrentJobListAsync(int courierId,
        DateTimeOffset startDate,
        DateTimeOffset endDate)
    {

        // Route masters are pay-only, not work for the driver
        var query = ExcludeRouteMasters(Context, Context.TucJobs
            .Where(j => j.UcjbCourierId == courierId)
            .Where(CurrentWorkListJob(startDate, endDate)));

        var jobs = await query
            .Select(JobMappings.JobDispatchMapping())
            .ToListAsync();

        var totalCount = jobs.Count;

        var mapItems = jobs.Select(j => new DispatchMapItem
        {
            JobId = j.Id,
            JobNo = j.JobNo,
            PickupAddress = j.PickupAddress,
            DeliveryAddress = j.DeliveryAddress,
            AssignedCourier = j.AssignedCourier
        }).ToList();

        var (economySpeedId, ecoDeliveryTime) = await GetEconomySpeedAndDeliveryTimeAsync();
        var now = _clock.TenantNow;
        foreach (var job in jobs)
        {
            job.AngularId = Guid.NewGuid();
            job.Remain = CalculateRemainTime(job, now, economySpeedId, ecoDeliveryTime);
        }

        return new JobSearchResult
        {
            Jobs = jobs,
            TotalCount = totalCount,
            HasMore = false,
            MapItems = mapItems
        };
    }

    /// <summary>
    /// Retrieves paginated job list for the dispatch page with full filtering support.
    /// </summary>
    /// <param name="queryParams">Query parameters including pagination, filters, and sorting.</param>
    /// <param name="isInternal">Whether the user is internal staff.</param>
    /// <param name="isUsTenant">Whether this is a US tenant.</param>
    /// <param name="clientIds">Comma-separated list of client IDs to filter by.</param>
    /// <param name="selectedViewIds">List of view IDs to filter by.</param>
    /// <param name="selectedClearListId">Optional clear list ID to filter by.</param>
    /// <param name="cancellationToken"></param>
    /// <returns>Paginated job search results.</returns>
    public async Task<JobSearchResult> JobListAsync(
        JobQueryParams queryParams,
        bool isInternal,
        bool isUsTenant,
        string clientIds,
        IReadOnlyList<int> selectedViewIds,
        int? selectedClearListId = null,
        CancellationToken cancellationToken = default) =>
        await DespatchQry(
            AppPage.Dispatch,
            queryParams,
            isInternal,
            isUsTenant,
            clientIds,
            selectedViewIds,
            null,
            selectedClearListId,
            cancellationToken
        );

    /// <summary>
    /// Gets the maximum auto late pickup alert threshold from system settings.
    /// </summary>
    public async Task<int> MaxAutoLatePickupAlertAsync()
    {
        var output = new OutputParameter<int?>();
        await Context.Procedures.GEN_qdfSetting_GetMaxAutoLatePickupAlertAsync(output);
        return output.Value ?? 0;
    }

    /// <summary>
    /// Gets the maximum auto late delivery alert threshold from system settings.
    /// </summary>
    public async Task<int> MaxAutoLateDeliveryAlertAsync()
    {
        var output = new OutputParameter<int?>();
        await Context.Procedures.GEN_qdfSetting_GetMaxAutoLateDeliveryAlertAsync(output);
        return output.Value ?? 0;
    }

    /// <summary>
    /// Retrieves all available job speeds/types.
    /// </summary>
    public async Task<IReadOnlyList<Suggestion>> GetSpeedsAsync() =>
        await Context.DesQryAllJobTypes
            .Select(x => new Suggestion { Id = x.JobTypeId, Text = x.Name })
            .ToListAsync();

    /// <summary>
    /// Retrieves the Dispatch row colour of every speed that has one.
    /// </summary>
    public async Task<IReadOnlyList<SpeedColour>> GetSpeedColoursAsync() =>
        await Context.TucJobTypes
            .Where(t => t.DispatchColour != null && t.DispatchColour.Trim() != "")
            .Select(t => new SpeedColour { SpeedId = t.UcjtId, Colour = t.DispatchColour })
            .ToListAsync();

    /// <summary>
    /// Searches job speeds/types by name.
    /// </summary>
    /// <param name="searchTerm">The search term to filter speeds by.</param>
    public async Task<IReadOnlyList<Suggestion>> GetSpeedsBySearchTermAsync(string searchTerm) =>
        await Context.DesQryAllJobTypes
            .Where(jt => EF.Functions.Like(jt.Name, $"%{searchTerm}%"))
            .Select(jt => new Suggestion { Id = jt.JobTypeId, Text = jt.Name })
            .ToListAsync();

    /// <summary>
    /// Retrieves all active Recurring Routes for the current tenant, ordered by name.
    /// Used by the Recurring Jobs Dashboard route filter dropdown.
    /// Inactive routes are intentionally excluded so dispatchers can't filter by
    /// retired routes that won't return any jobs anyway.
    /// </summary>
    public async Task<IReadOnlyList<Suggestion>> GetActiveRoutesAsync() =>
        await Context.Routes
            .Where(r => r.Active)
            .OrderBy(r => r.Name)
            .Select(r => new Suggestion { Id = r.RouteId, Text = r.Name })
            .ToListAsync();

    /// <summary>
    /// Retrieves active contacts for a specific client.
    /// </summary>
    /// <param name="clientId">The client ID to get contacts for.</param>
    public async Task<IReadOnlyList<Suggestion>> GetContactsByClientIdAsync(int clientId)
    {
        if (!await Context.IsClientVisibleAsync(clientId))
        {
            return [];
        }

        return await Context.UtlQryContactLookups
            .Join(
                Context.TblClientContacts,
                s => s.ContactId,
                cc => cc.ContactId,
                (s, cc) => new { s, cc }
            )
            .Where(x => x.cc.ClientId == clientId && x.s.Active)
            // Branch-limited staff: only a client they can see, or the client of a job they can see (a job shows its own
            // client even when it belongs to another branch). Everyone else is unaffected.
            .Where(_ => !Context.CurrentIsBranchScoped
                        || Context.TucClients.Any(c => c.UcclId == clientId)
                        || Context.TucJobs.Any(j => j.UcjbClientId == clientId)
                        || Context.TucJobArchives.Any(j => j.UcjbClientId == clientId)
                        || Context.TucJobBookings.Any(j => j.UcbkClientId == clientId))
            .Select(x => new Suggestion { Id = x.s.ContactId, Text = x.s.UcctFirstname + Space + x.s.UcctSurname })
            .Distinct()
            .ToListAsync();
    }

    /// <summary>
    /// Retrieves available locations where parcels can be left if recipient not home.
    /// </summary>
    public async Task<IReadOnlyList<Lookup>> LeaveParcelLocationsAsync() =>
        await Context.TblJobLeaveNotHomes
            .OrderBy(l => l.Sequence)
            .Select(x => new Lookup { Id = x.LeaveNotHomeId, Text = x.Name })
            .ToListAsync();

    /// <summary>
    /// Retrieves available undeliverable location options (e.g., wrong address, refused).
    /// </summary>
    public async Task<IReadOnlyList<UndeliverableLocation>> UndeliverableLocationsAsync() =>
        await Context.TblUndeliverableLocations
            .OrderBy(u => u.Name)
            .Select(x => new UndeliverableLocation
            {
                Id = x.UndeliverableLocationId,
                Text = x.Name,
                JobStatusId = x.JobTypeId
            })
            .ToListAsync();

    /// <summary>
    /// Retrieves available internal job statuses for dispatch workflow.
    /// </summary>
    public async Task<IReadOnlyList<InternalStatus>> GetInternalStatusListAsync() =>
        await Context
            .TucJobInternalStatuses
            .Where(x => x.Tcis != (int)InternalJobStatus.OvernightCp
                        && x.Tcis != (int)InternalJobStatus.ActionRequired)
            .OrderBy(u => u.Tcis)
            .Select(x => new InternalStatus
            {
                Id = x.Tcis,
                Text = x.TcisName,
                DefaultSchedule = x.DefaultSchedule,
                DefaultMins = x.DefaultMinutes
            })
            .ToListAsync();

    /// <summary>
    /// Retrieves all available job statuses.
    /// </summary>
    public async Task<IReadOnlyList<Suggestion>> GetStatusListAsync() =>
        await Context.TucJobStatuses
            .OrderBy(s => s.UcjsName)
            .Select(s => new Suggestion { Id = s.UcjsId, Text = s.UcjsName })
            .ToListAsync();

    /// <summary>
    /// Retrieves event types for customer service, general events, and partner-task events.
    /// 'PT' covers the inter-tenant job-change-request workflow (Partner Change Request /
    /// Approved / Rejected / Applied).
    /// </summary>
    public async Task<IReadOnlyList<Suggestion>> EventTypeListAsync() =>
        await Context.TucEventTypes
            .Where(u => u.UcetGroup == "CS" || u.UcetGroup == "GE" || u.UcetGroup == "PT")
            .OrderBy(u => u.UcetName)
            .Select(x => new Suggestion { Id = x.UcetId, Text = x.UcetName })
            .ToListAsync();

    /// <summary>
    /// Retrieves pricing breakdown components for a job or prebook job.
    /// </summary>
    /// <param name="jobId">The job or prebook job ID.</param>
    /// <param name="isPrebook">True if querying a prebook job.</param>
    /// <param name="isArchived">True if querying an archived job (skips live table lookup).</param>
    /// <returns>List of charge components making up the total price.</returns>
    public async Task<IReadOnlyList<ChargeViewModel>> GetJobPriceBreakdownAsync(int jobId,
        bool isPrebook, bool isArchived = false)
    {
        // A network partner never sees the tenant's PricingBreakdown rows — only their own pay
        // (CourierPayment / CourierFuel), read from the job itself. See JobRepository.NetworkPartner.cs.
        if (Context.CurrentIsNetworkPartner)
        {
            return await GetNetworkPartnerPriceBreakdownAsync(jobId, isArchived);
        }

        if (isPrebook)
        {
            var effectivePrebookId = await Context.GetEffectiveJobBookingIdAsync(jobId);
            var prebookBreakdowns = await Context.PricingBreakdowns
                .Where(p => p.PrebookJobId == jobId)
                .Select(p => new ChargeViewModel
                {
                    ChargeId = p.PricingBreakdownId,
                    Amount = p.ChargeAmount,
                    Name = p.ChargeName,
                    JobId = p.JobId,
                    PrebookJobId = p.PrebookJobId,
                    CostAmount = p.CostAmount
                })
                .ToListAsync();

            if (prebookBreakdowns.Count == 0 && effectivePrebookId != jobId)
            {
                prebookBreakdowns = await Context.PricingBreakdowns
                    .Where(p => p.PrebookJobId == effectivePrebookId)
                    .Select(p => new ChargeViewModel
                    {
                        ChargeId = p.PricingBreakdownId,
                        Amount = p.ChargeAmount,
                        Name = p.ChargeName,
                        JobId = p.JobId,
                        PrebookJobId = p.PrebookJobId,
                        CostAmount = p.CostAmount
                    })
                    .ToListAsync();
            }

            return prebookBreakdowns;
        }

        if (isArchived)
        {
            var effectiveArchiveJobId = await Context.GetEffectiveArchiveJobIdAsync(jobId);
            if (effectiveArchiveJobId == 0)
            {
                return [];
            }

            var archiveBreakdowns = await Context.PricingBreakdownArchives
                .Where(p => p.JobId == jobId)
                .Select(p => new ChargeViewModel
                {
                    ChargeId = p.PricingBreakdownId,
                    Amount = p.ChargeAmount,
                    Name = p.ChargeName,
                    JobId = p.JobId,
                    PrebookJobId = p.PrebookJobId,
                    CostAmount = p.CostAmount
                })
                .ToListAsync();

            if (archiveBreakdowns.Count == 0 && effectiveArchiveJobId != jobId)
            {
                archiveBreakdowns = await Context.PricingBreakdownArchives
                    .Where(p => p.JobId == effectiveArchiveJobId)
                    .Select(p => new ChargeViewModel
                    {
                        ChargeId = p.PricingBreakdownId,
                        Amount = p.ChargeAmount,
                        Name = p.ChargeName,
                        JobId = p.JobId,
                        PrebookJobId = p.PrebookJobId,
                        CostAmount = p.CostAmount
                    })
                    .ToListAsync();
            }

            return archiveBreakdowns;
        }

        var effectiveJobId = await Context.GetEffectiveJobIdAsync(jobId);
        if (effectiveJobId != 0)
        {
            var pricingBreakdowns = await Context.PricingBreakdowns
                .Where(p => p.JobId == jobId)
                .Select(p => new ChargeViewModel
                {
                    ChargeId = p.PricingBreakdownId,
                    Amount = p.ChargeAmount,
                    Name = p.ChargeName,
                    JobId = p.JobId,
                    PrebookJobId = p.PrebookJobId,
                    CostAmount = p.CostAmount,
                    ChildJobId = p.ChildJobId,
                    CanSuppressRule = Context.JobAccessorialCharges.Any(j => j.JobId == (p.ChildJobId ?? p.JobId) && j.AppliedByRule
                        && Context.AccessorialCharges.Any(a => a.AccessorialChargeId == j.AccessorialChargeId && a.Name == p.ChargeName)),
                })
                .ToListAsync();

            if (pricingBreakdowns.Count == 0 && effectiveJobId != jobId)
            {
                pricingBreakdowns = await Context.PricingBreakdownAllocations
                    .Where(a => a.LegJobId == jobId)
                    .Join(Context.PricingBreakdowns,
                        a => a.ParentPricingBreakdownId, p => p.PricingBreakdownId,
                        (a, p) => new ChargeViewModel
                        {
                            ChargeId = p.PricingBreakdownId,
                            Amount = a.ChargeAmount,
                            Name = p.ChargeName,
                            JobId = p.JobId,
                            PrebookJobId = p.PrebookJobId,
                            CostAmount = a.CostAmount,
                            ChildJobId = jobId
                        })
                    .ToListAsync();
            }

            if (pricingBreakdowns.Count == 0 && effectiveJobId != jobId)
            {
                var hasAttributedRows = await Context.PricingBreakdowns
                    .AnyAsync(p => p.JobId == effectiveJobId && p.ChildJobId != null);

                pricingBreakdowns = await Context.PricingBreakdowns
                    .Where(p => p.JobId == effectiveJobId && (!hasAttributedRows || p.ChildJobId == jobId))
                    .Select(p => new ChargeViewModel
                    {
                        ChargeId = p.PricingBreakdownId,
                        Amount = p.ChargeAmount,
                        Name = p.ChargeName,
                        JobId = p.JobId,
                        PrebookJobId = p.PrebookJobId,
                        CostAmount = p.CostAmount,
                        ChildJobId = p.ChildJobId
                    })
                    .ToListAsync();
            }

            if (pricingBreakdowns.Count != 0)
            {
                return pricingBreakdowns;
            }
        }

        var archiveJobId = await Context.GetEffectiveArchiveJobIdAsync(jobId);
        if (archiveJobId == 0)
        {
            return [];
        }

        return await Context.PricingBreakdownArchives
            .Where(p => p.JobId == archiveJobId)
            .Select(p => new ChargeViewModel
            {
                ChargeId = p.PricingBreakdownId,
                Amount = p.ChargeAmount,
                Name = p.ChargeName,
                JobId = p.JobId,
                PrebookJobId = p.PrebookJobId,
                CostAmount = p.CostAmount
            })
            .ToListAsync();
    }

    /// <summary>
    /// Suggests fuel-surcharge revenue/cost amounts for a manually-added price breakdown line,
    /// using the same fuel rate (UTL_fncMFV_FAF_Rates) and driver fuel percentage (VehicleSize)
    /// that auto-computed charges use. Resolved live against the job's client/booked date/vehicle
    /// size rather than frozen at add-time, matching how the rest of pricing always recomputes
    /// fresh from current rates.
    /// </summary>
    public async Task<SuggestedFuelChargeViewModel> GetSuggestedFuelChargeAsync(int jobId, decimal chargeAmount,
        bool isPrebook, bool isArchived = false)
    {
        int? clientId;
        DateTime? bookedDate;
        int? vehicleSizeId;

        if (isPrebook)
        {
            var effectivePrebookId = await Context.GetEffectiveJobBookingIdAsync(jobId);
            var job = await Context.TucJobBookings
                .Where(j => j.UcbkId == effectivePrebookId)
                .Select(j => new { j.UcbkClientId, j.UcbkDate, j.UcbkSize })
                .FirstOrDefaultAsync();
            clientId = job?.UcbkClientId;
            bookedDate = job?.UcbkDate;
            vehicleSizeId = job?.UcbkSize;
        }
        else if (isArchived)
        {
            var effectiveArchiveJobId = await Context.GetEffectiveArchiveJobIdAsync(jobId);
            var job = await Context.TucJobArchives
                .Where(j => j.UcjbId == effectiveArchiveJobId)
                .Select(j => new { j.UcjbClientId, j.UcjbDate, j.UcjbSize })
                .FirstOrDefaultAsync();
            clientId = job?.UcjbClientId;
            bookedDate = job?.UcjbDate;
            vehicleSizeId = job?.UcjbSize;
        }
        else
        {
            var effectiveJobId = await Context.GetEffectiveJobIdAsync(jobId);
            var job = await Context.TucJobs
                .Where(j => j.UcjbId == effectiveJobId)
                .Select(j => new { j.UcjbClientId, UcjbDate = (DateTime?)j.UcjbDate, j.UcjbSize })
                .FirstOrDefaultAsync();
            clientId = job?.UcjbClientId;
            bookedDate = job?.UcjbDate;
            vehicleSizeId = job?.UcjbSize;
        }

        if (clientId is null)
        {
            return new SuggestedFuelChargeViewModel { FuelChargeAmount = 0m, FuelCostAmount = 0m };
        }

        var mfv = await Context.TucJobs
            .Select(_ => DespatchContext.UTL_fncMFV_FAF_Rates(clientId, bookedDate, null, vehicleSizeId))
            .FirstOrDefaultAsync() ?? 0m;

        var driverFuelPercentage = vehicleSizeId.HasValue
            ? await Context.VehicleSizes
                .Where(v => v.VehicleSizeId == vehicleSizeId)
                .Select(v => (decimal?)v.FuelPercentage)
                .FirstOrDefaultAsync() ?? 0m
            : 0m;

        var fuelChargeAmount = Math.Round(chargeAmount * mfv, 2);
        var fuelCostAmount = Math.Round(fuelChargeAmount * driverFuelPercentage, 2);

        return new SuggestedFuelChargeViewModel
        {
            FuelChargeAmount = fuelChargeAmount,
            FuelCostAmount = fuelCostAmount
        };
    }

    /// <summary>
    /// Gets the name of a staff member by ID.
    /// </summary>
    public async Task<string> GetStaffNameAsync(int staffId) => await Context.TucStaffs
        .Where(s => s.UcstId == staffId)
        .Select(s => s.UcstFirstName + " " + s.UcstLastName)
        .FirstOrDefaultAsync();

    /// <summary>
    /// Retrieves job details needed for late call notification processing.
    /// </summary>
    public async Task<JobLateCallDto> GetJobForLateCallAsync(int jobId) =>
        await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(JobMappings.JobLateCallMapping)
            .FirstOrDefaultAsync();

    /// <summary>
    /// Retrieves all available time zone options for selection.
    /// </summary>
    public async Task<IReadOnlyList<TimeZoneSuggestion>> GetTimeZoneOptions() =>
        await Context.TimeZones
            .Select(t => new TimeZoneSuggestion
            {
                Id = t.Id,
                Text = t.DisplayName + " " + t.Code,
                TimeZoneIana = t.Name
            })
            .OrderBy(tz => tz.TimeZoneIana)
            .ToListAsync();

    /// <summary>
    /// Checks if a job number already exists in the system.
    /// </summary>
    public async Task<bool> JobNumberExistsAsync(string jobNumber) =>
        await Context.JobNumberExistsAsync(jobNumber);

    /// <summary>
    /// Calculates the raw price for a nationwide service job using the database function.
    /// </summary>
    public async Task<decimal> GetNationwideServiceRawPriceAsync(int? clientId,
        int? fromSuburbId,
        int? toSuburbId,
        int? speed,
        int? size,
        float? weight,
        int? quantity,
        int? type)
    {
        var result = await Context.TucJobs
            .Select(j => DespatchContext.UTL_fncS_GetNationwideService_RawPrice(
                clientId,
                fromSuburbId,
                toSuburbId,
                speed,
                size,
                weight,
                quantity,
                type))
            .FirstOrDefaultAsync();

        return result ?? 0m;
    }

    public Task<bool> IsJobVisibleAsync(int jobId) => Context.IsJobVisibleAsync(jobId);

    public Task<bool> IsMediaKeyVisibleAsync(string key) => Context.IsMediaKeyVisibleAsync(key);

    /// <summary>
    /// Retrieves detailed dispatch information for a job, checking both active and archived tables.
    /// </summary>
    /// <param name="jobId">The job ID to retrieve.</param>
    /// <returns>Dispatch job view model with full details including addresses, courier, and status.</returns>
    public async Task<DispatchJobViewModel> GetDispatchJobDetailAsync(int jobId,
        CancellationToken cancellationToken = default)
    {

        var activeJob = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(JobMappings.JobDispatchMapping())
            .TagWith("DispatchJobDetail - Live")
            .FirstOrDefaultAsync(cancellationToken);

        if (activeJob != null)
        {
            var archivedStatus = await Context.TblJobs
                .Where(j => j.JobId == jobId)
                .Select(j => j.Archived ?? false)
                .FirstOrDefaultAsync(cancellationToken);

            activeJob.IsArchived = archivedStatus;
            if (Context.CurrentIsNetworkPartner)
            {
                activeJob.Amount = (await GetNetworkPartnerPayAsync(jobId))?.Total;
            }

            return activeJob;
        }

        if (!await Context.IsJobVisibleAsync(jobId))
        {
            return null;
        }

        var archivedJobQuery =
            from j in Context.TblJobs
            join c in Context.TucCouriers on j.CourierId equals c.UccrId into courierJoin
            from co in courierJoin.DefaultIfEmpty()
            join y in Context.TucSuburbs on j.FromSuburbId equals y.UcsuId into fromJoin
            from fs in fromJoin.DefaultIfEmpty()
            join z in Context.TucSuburbs on j.ToSuburbId equals z.UcsuId into toJoin
            from ts in toJoin.DefaultIfEmpty()
            join t in Context.TucJobTypes on j.Speed equals t.UcjtId into speedJoin
            from speed in speedJoin.DefaultIfEmpty()
            join s in Context.TucJobStatuses on j.Status equals s.UcjsId into statusJoin
            from status in statusJoin.DefaultIfEmpty()
            join rt in Context.TucJobReadTrackers on j.JobId equals rt.JobId into rtJoin
            from readTracker in rtJoin.DefaultIfEmpty()
            join vs in Context.VehicleSizes on j.Size equals vs.VehicleSizeId into vsJoin
            from vehicleSize in vsJoin.DefaultIfEmpty()
            join cl in Context.TucClients on j.ClientId equals cl.UcclId into clientJoin
            from client in clientJoin.DefaultIfEmpty()
            where j.JobId == jobId
            select new DispatchJobViewModel
            {
                Id = j.JobId,
                HasBeenRead = readTracker != null && readTracker.HasBeenRead,
                IsParentOrSingle = !j.ParentId.HasValue || j.ParentId == j.JobId,
                ParentId = j.ParentId,

                IsFlightJob = j.NationwideLegRole == (byte)NationwideLegRole.Flight
                          || ((j.NationwideLegRole == null || j.NationwideLegRole < 1 || j.NationwideLegRole > 3)
                              && speed != null
                              && speed.Grouping != null
                              && (speed.Grouping.GroupingName == SpeedGroupingNames.Flight
                                  || speed.Grouping.GroupingName == SpeedGroupingNames.NationwideFlight)),
                IsAgentJob = (j.NationwideLegRole >= 1 && j.NationwideLegRole <= 3)
                         ? (j.NationwideLegRole == (byte)NationwideLegRole.Pickup || j.NationwideLegRole == (byte)NationwideLegRole.Delivery)
                         : (speed != null
                            && speed.Grouping != null
                            && (speed.Grouping.GroupingName == SpeedGroupingNames.Agent
                                || speed.Grouping.GroupingName == SpeedGroupingNames.NationwideAgent)),

                Vehicle = vehicleSize != null
                    ? new Suggestion
                    {
                        Id = vehicleSize.VehicleSizeId,
                        Text = vehicleSize.VehicleName
                    }
                    : null,
                Time = j.Time,
                ClientId = j.ClientId,
                Client = j.ClientCode,
                ClientName = client != null ? client.UcclName : string.Empty,

                From = fs != null ? fs.UcsuName : null,
                ToSuburbId = j.ToSuburbId,
                JobNo = j.Number,
                FromAddress = j.FromAddress,
                ToAddress = j.ToAddress,
                PickupAddress = new AddressViewModel
                {
                    AddressLine1 = j.PickupAddressLine1,
                    AddressLine2 = j.PickupAddressLine2,
                    AddressLine3 = j.PickupAddressLine3,
                    AddressLine4 = j.PickupAddressLine4,
                    AddressLine5 = j.PickupAddressLine5,
                    AddressLine6 = j.PickupAddressLine6,
                    AddressLine7 = j.PickupAddressLine7,
                    AddressLine8 = j.PickupAddressLine8,
                    Latitude = j.PickUpLatitude,
                    Longitude = j.PickUpLongitude
                },
                DeliveryAddress = new AddressViewModel
                {
                    AddressLine1 = j.DeliveryAddressLine1,
                    AddressLine2 = j.DeliveryAddressLine2,
                    AddressLine3 = j.DeliveryAddressLine3,
                    AddressLine4 = j.DeliveryAddressLine4,
                    AddressLine5 = j.DeliveryAddressLine5,
                    AddressLine6 = j.DeliveryAddressLine6,
                    AddressLine7 = j.DeliveryAddressLine7,
                    AddressLine8 = j.DeliveryAddressLine8,
                    Latitude = j.DeliveryLatitude,
                    Longitude = j.DeliveryLongitude
                },
                Courier = co != null ? co.Code : null,
                CourierData = co != null
                    ? new CourierData
                    {
                        Courier = co.Code,
                        CourierNumber = co.Code,
                        CourierId = co.UccrId,
                        CourierMobile = co.UccrMobile,
                        CourierName = co.UccrName + " " + co.UccrSurname
                    }
                    : null,
                AssignedCourier = co != null
                    ? new Suggestion
                    {
                        Id = co.UccrId,
                        Text = co.UccrName + " " + co.UccrSurname
                    }
                    : null,
                StatusId = j.Status,
                Status = status != null ? status.UcjsCode : null,
                StatusName = status != null ? status.UcjsName : null,
                Speed = speed != null ? speed.ShortName : null,
                SpeedId = j.Speed,
                JobTypeMins = speed != null ? speed.Minutes : null,
                PreBook = false,
                PickUpLatitude = j.PickUpLatitude,
                PickUpLongitude = j.PickUpLongitude,
                DeliveryLatitude = j.DeliveryLatitude,
                DeliveryLongitude = j.DeliveryLongitude,
                Booked = j.Date.HasValue
                    ? new DateTime(
                        j.Date.Value.Year,
                        j.Date.Value.Month,
                        j.Date.Value.Day,
                        j.Time.HasValue ? j.Time.Value.Hour : 0,
                        j.Time.HasValue ? j.Time.Value.Minute : 0,
                        j.Time.HasValue ? j.Time.Value.Second : 0
                    )
                    : null,
                IsArchived = j.Archived ?? false,
                Locked = j.Locked.HasValue ? j.Locked != 0 : null,
                ToAirportId = j.ToAirportId,
                FromAirportId = j.FromAirportId,
                PickupContact = j.PickupFromContact,
                DeliveryContact = j.DeliverToContact
                // No Amount here today - the live branch above substitutes it for a network
                // partner (CurrentIsNetworkPartner). If Amount is ever added to this archived
                // projection, it needs the same substitution or it reopens the revenue leak.
            };

        return await archivedJobQuery.FirstOrDefaultAsync();
    }

    /// <summary>
    /// Determines if a job has a parent (is a child job in a split or family).
    /// </summary>
    /// <param name="jobId">The job ID to check.</param>
    /// <returns>True if the job has a parent.</returns>
    public async Task<bool> IsJobParentAsync(int jobId)
    {
        var jobInfo = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => new { HasParent = j.ParentId.HasValue })
            .FirstOrDefaultAsync();

        if (jobInfo != null)
        {
            return jobInfo.HasParent;
        }

        var bookingInfo = await Context.TucJobBookings
            .Where(j => j.UcbkId == jobId)
            .Select(j => new { HasParent = j.ParentId.HasValue })
            .FirstOrDefaultAsync();

        return bookingInfo?.HasParent ?? false;
    }

    /// <summary>
    /// Determines if a bulk job has a parent (is a child in a family).
    /// </summary>
    /// <param name="bulkJobId">The bulk job ID to check.</param>
    /// <returns>True if the bulk job has a parent.</returns>
    public async Task<bool> IsBulkJobParent(int bulkJobId) =>
        await Context.TblBulkJobs
            .Where(j => j.BulkJobId == bulkJobId)
            .Select(j => j.ParentId.HasValue || j.BulkParentId.HasValue)
            .FirstOrDefaultAsync();

    public async Task<List<JobItemTypeDto>> GetJobItemTypesAsync(int? jobId, int? bulkJobId, int? bookingId = null)
    {
        if (bulkJobId.HasValue)
        {
            var id = bulkJobId.Value;
            return await Context.TblBulkJobItemTypes
                .Where(jit => jit.JobId == id)
                .Select(jit => new JobItemTypeDto
                {
                    ItemId = jit.ItemId,
                    Name = jit.ItemType.Name,
                    Quantity = jit.Quantity
                })
                .ToListAsync();
        }

        if (bookingId.HasValue)
        {
            var effectiveBookingId = await Context.GetEffectiveJobBookingIdAsync(bookingId.Value);
            return await Context.TucJobBookingItemTypes
                .Where(jit => jit.BookingId == effectiveBookingId)
                .Select(jit => new JobItemTypeDto
                {
                    ItemId = jit.ItemId,
                    Name = jit.ItemType.Name,
                    Quantity = jit.Quantity
                })
                .ToListAsync();
        }

        if (!jobId.HasValue)
        {
            return [];
        }

        var jid = jobId.Value;

        var active = Context.TucJobItemTypes
            .Where(jit => jit.JobId == jid)
            .Select(jit => new JobItemTypeDto
            {
                ItemId = jit.ItemId,
                Name = jit.ItemType.Name,
                Quantity = jit.Quantity
            });

        var archive = Context.TucJobItemTypesArchives
            .Where(jit => jit.JobId == jid)
            .Select(jit => new JobItemTypeDto
            {
                ItemId = jit.ItemId,
                Name = jit.ItemType.Name,
                Quantity = jit.Quantity
            });

        return await active.Concat(archive).ToListAsync();
    }

    /// <summary>
    /// Retrieves a job by ID including its related family jobs, marking it as read.
    /// </summary>
    /// <param name="jobId">The job ID to retrieve.</param>
    /// <returns>Job group containing the job and related jobs.</returns>
    public async Task<JobGroupViewModel> GetJobByIdAsync(int jobId, CancellationToken cancellationToken = default)
    {
        try
        {
            _ = MarkJobAsReadAsync(jobId);

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var group = await LoadJobGroupAsync(jobId, cancellationToken);
            Log.Information("JobDetail {JobId} (family of {FamilySize}) loaded in {ElapsedMs}ms",
                jobId, 1 + (group?.RelatedJobs?.Count ?? 0), stopwatch.ElapsedMilliseconds);
            return group;
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            Log.Error(e, "Error occurred getting job {JobId}. Please see exception", jobId);
            throw;
        }
    }

    /// <summary>
    /// Retrieves a single job by ID without marking it as read, for lookups made on the user's
    /// behalf (the Auto-mate chat) that must not look as if the user opened the job.
    /// </summary>
    public async Task<JobViewModel> GetJobWithoutMarkingReadAsync(int jobId) =>
        (await LoadJobGroupAsync(jobId)).Job;

    private async Task<JobGroupViewModel> LoadJobGroupAsync(int jobId, CancellationToken cancellationToken = default)
    {
        var result = await GetLiveJobByIdAsync(jobId, cancellationToken)
                     ?? await GetArchivedJobByIdAsync(jobId, cancellationToken);

        // A network partner sees their pay in place of the tenant's charge, on every job in the
        // group. Done here, not in the mapping, so the tenant's figure never reaches the client.
        if (Context.CurrentIsNetworkPartner)
        {
            await SubstituteNetworkPartnerChargesAsync(result);
        }

        return result;
    }

    /// <summary>
    /// Retrieves a single job by ID without related jobs.
    /// </summary>
    /// <param name="jobId">The job ID to retrieve.</param>
    /// <returns>The job view model.</returns>
    public async Task<JobViewModel> GetSingleJobById(int jobId)
    {
        try
        {
            var jobGroup = await GetJobByIdAsync(jobId);
            return jobGroup.Job;
        }
        catch (Exception e)
        {
            Log.Error(e, "Error occurred getting job {JobId}. Please see exception", jobId);
            throw;
        }
    }

    /// <summary>
    /// Finds the 3 closest airports to a given coordinate using Haversine distance approximation.
    /// </summary>
    /// <param name="latitude">Reference latitude.</param>
    /// <param name="longitude">Reference longitude.</param>
    /// <returns>List of closest airports with distance and agent info.</returns>
    public async Task<IReadOnlyList<AddressWithAgent>> GetClosestAirportsAsync(
        decimal latitude,
        decimal longitude
    )
    {
        try
        {
            var latRad = (double)latitude / 57.3;

            var closestAirports = await Context
                .TblAirports.Where(a => a.Active)
                .Select(a => new AddressWithAgent
                {
                    AirportId = a.AirportId,
                    AirportCode = a.AirportCode,
                    StreetAddress = a.StreetAddress,
                    City = a.Name,
                    AgentId = a.AgentId ?? 0,
                    Latitude = a.Latitude,
                    Longitude = a.Longitude,
                    Distance = (decimal)
                        Math.Sqrt(
                            Math.Pow(110.574 * ((double)latitude - (double)a.Latitude), 2)
                            + Math.Pow(
                                110.574
                                * ((double)a.Longitude - (double)longitude)
                                * Math.Cos(latRad),
                                2
                            )
                        )
                })
                .OrderBy(a => a.Distance)
                .Take(3)
                .ToListAsync();

            return closestAirports;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(ex, nameof(JobRepository),
                    nameof(GetClosestAirportsAsync)));
            throw;
        }
    }

    /// <summary>
    /// Retrieves a job type/speed by ID including its grouping information.
    /// </summary>
    /// <param name="speedId">The job type ID.</param>
    /// <returns>The job type entity with grouping.</returns>
    public async Task<TucJobType> GetJobTypeByIdAsync(int speedId) =>
        await Context.TucJobTypes
            .Include(s => s.Grouping)
            .FirstOrDefaultAsync(x => x.UcjtId == speedId) ??
        throw new KeyNotFoundException($"Job type with ID {speedId} not found");

    /// <summary>
    /// Retrieves aggregate statistics for the overview page (active, completed, inactive counts).
    /// </summary>
    public async Task<OverviewStatsViewModel> GetOverviewStatsAsync()
    {
        var baseQuery = Context.TucJobs.Where(j => j.InverseParent.Count != 0);

        var stats = await baseQuery
            .GroupBy(j => true)
            .Select(g => new OverviewStatsViewModel
            {
                Active = g.Count(j =>
                    j.UcjbStatus.HasValue
                    && JobStatusGroups.Active.Contains(j.UcjbStatus.Value)
                    && !j.UcjbVoid
                ),
                Completed = g.Count(j =>
                    j.UcjbStatus.HasValue
                    && JobStatusGroups.Completed.Contains(j.UcjbStatus.Value)
                    && !j.UcjbVoid
                ),
                Inactive = g.Count(j => j.UcjbVoid)
            })
            .FirstOrDefaultAsync();

        return stats
               ?? new OverviewStatsViewModel
               {
                   Active = 0,
                   Inactive = 0,
                   Completed = 0
               };
    }

    /// <summary>
    /// Retrieves scan history for a job within the last 3 days. The job number
    /// is resolved server-side from tucJob (with a tucJobArchive fallback) or
    /// tblBulkJob, so the equality match on tblBulkScan.Scan is immune to any
    /// client-side formatting drift between currentJob.jobNo and the barcode
    /// that landed in tblBulkScan.
    /// </summary>
    /// <param name="runDate">Reference date for the search window.</param>
    /// <param name="jobId">Job id to resolve a job number for.</param>
    /// <param name="isBulkJob">When true, resolve via tblBulkJob; otherwise tucJob with archive fallback.</param>
    /// <returns>List of scan events with courier and timestamp details.</returns>
    public async Task<IReadOnlyList<ScanDetailResult>> ScanList(DateTimeOffset? runDate,
        int jobId, bool isBulkJob)
    {
        string jobNumber;
        var scanKeys = new HashSet<string>();

        if (isBulkJob)
        {
            var bulk = await Context.TblBulkJobs
                .Where(j => j.BulkJobId == jobId)
                .Select(j => new
                {
                    j.JobNumber,
                    ItemBulkJobId = j.BulkParentId ?? j.BulkJobId,
                    j.Barcode
                })
                .FirstOrDefaultAsync();

            jobNumber = bulk?.JobNumber;
            if (string.IsNullOrEmpty(jobNumber))
            {
                Log.Information(
                    "ScanList: no job number resolved for jobId={JobId} isBulkJob={IsBulkJob}",
                    jobId, true);
                return [];
            }

            scanKeys.Add(jobNumber);
            if (!string.IsNullOrEmpty(bulk.Barcode))
            {
                scanKeys.Add(bulk.Barcode);
            }

            var liveJobId = await Context.TblBulkJobs
                .Where(j => j.BulkJobId == bulk.ItemBulkJobId && j.Done && j.JobId != null)
                .Select(j => j.JobId)
                .FirstOrDefaultAsync();

            var bulkBarcodes = liveJobId != null
                ? await Context.TucJobItems
                    .Where(ji => ji.JobId == liveJobId && ji.Barcode != null)
                    .Select(ji => ji.Barcode)
                    .ToListAsync()
                : await Context.TblBulkJobItems
                    .Where(ji => ji.JobId == bulk.ItemBulkJobId && ji.Barcode != null)
                    .Select(ji => ji.Barcode)
                    .ToListAsync();
            scanKeys.UnionWith(bulkBarcodes);
        }
        else
        {
            jobNumber = await Context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(j => j.UcjbNumber)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrEmpty(jobNumber))
            {
                scanKeys.UnionWith(await Context.TucJobItems
                    .Where(ji => ji.JobId == jobId && ji.Barcode != null)
                    .Select(ji => ji.Barcode)
                    .ToListAsync());
            }
            else
            {
                jobNumber = await Context.TucJobArchives
                    .Where(j => j.UcjbId == jobId)
                    .Select(j => j.UcjbNumber)
                    .FirstOrDefaultAsync();

                if (string.IsNullOrEmpty(jobNumber))
                {
                    Log.Information(
                        "ScanList: no job number resolved for jobId={JobId} isBulkJob={IsBulkJob}",
                        jobId, false);
                    return [];
                }

                scanKeys.UnionWith(await Context.TucJobItemsArchives
                    .Where(ji => ji.JobId == jobId && ji.Barcode != null)
                    .Select(ji => ji.Barcode)
                    .ToListAsync());
            }

            scanKeys.Add(jobNumber);
        }

        var scanKeyList = scanKeys.ToList();

        runDate ??= _clock.TenantNow;
        var cutoffDate = runDate.Value.AddDays(-3).DateTime;

        var query = from bs in Context.TblBulkScans
            join courier in Context.TucCouriers on bs.CourierId equals courier.UccrId into courierJoin
            from courier in courierJoin.DefaultIfEmpty()
            join runViewerTransferTo in Context.TucCouriers on bs.ToCourierId equals runViewerTransferTo.UccrId into
                rvtJoin
            from runViewerTransferTo in rvtJoin.DefaultIfEmpty()
            where bs.ScanDateTime > cutoffDate && scanKeyList.Contains(bs.Scan)
            orderby bs.ScanDateTime
            select new
            {
                bs.BulkScanId,
                Courier = courier == null
                    ? (CourierLite?)null
                    : new CourierLite(courier.UccrId, courier.Code, courier.UccrName, courier.UccrSurname),
                bs.ScanDateTime,
                bs.ScanType,
                bs.RunName,
                TransferTo = bs.ToCourier == null
                    ? (CourierLite?)null
                    : new CourierLite(bs.ToCourier.UccrId, bs.ToCourier.Code, bs.ToCourier.UccrName,
                        bs.ToCourier.UccrSurname),
                RunViewerTransferTo = bs.CourierId == 999 && runViewerTransferTo != null && runViewerTransferTo.Active
                    ? new CourierLite(runViewerTransferTo.UccrId, runViewerTransferTo.Code,
                        runViewerTransferTo.UccrName, runViewerTransferTo.UccrSurname)
                    : (CourierLite?)null
            };

        const int maxScanRows = 1000;
        var results = await query
            .AsNoTracking()
            .Take(maxScanRows)
            .Select(s => new ScanDetailResult
            {
                BulkScanId = s.BulkScanId,
                ScanDateTime = s.ScanDateTime,
                ScanDetail = GetScanDetail(s.ScanType),
                Courier = GetCourierDescription(s.ScanType, s.Courier, s.TransferTo, s.RunViewerTransferTo, s.RunName)
            })
            .ToListAsync();

        Log.Information(
            "ScanList: jobId={JobId} isBulkJob={IsBulkJob} jobNumber={JobNumber} keyCount={KeyCount} count={Count}",
            jobId, isBulkJob, jobNumber, scanKeyList.Count, results.Count);

        return results;
    }

    /// <summary>
    /// Validates that a live (non-archived), non-void job exists with this number, so it can take part in a POD swap.
    /// </summary>
    public async Task<bool> ValidatePodSwapAsync(string jobNumber) =>
        await Context.TucJobs.AnyAsync(j => j.UcjbNumber == jobNumber && !j.UcjbVoid);

    /// <summary>
    /// Resolves a job number to its canonical job id. Returns null when no job
    /// with that number exists. Job numbers are unique per job; if more than one
    /// row ever shares a number, the most recent (highest id) wins.
    /// </summary>
    public async Task<int?> GetJobIdByNumberAsync(string jobNumber) =>
        await Context.TblJobs
            .Where(j => j.Number == jobNumber)
            .OrderByDescending(j => j.JobId)
            .Select(j => (int?)j.JobId)
            .FirstOrDefaultAsync();

    /// <summary>
    /// Calculates the total amount (including fuel surcharge) from a base amount using the database function.
    /// </summary>
    /// <param name="jobId">The job ID to calculate the total for.</param>
    /// <param name="baseAmount">The raw base amount without fuel.</param>
    /// <returns>The calculated total amount including fuel surcharge.</returns>
    public async Task<decimal> GetTotalAmountFromBaseAsync(int jobId, decimal baseAmount) =>
        await Context.TucJobs
            .Select(_ => DespatchContext.UTL_fncJob_RawBaseToAmount(jobId, baseAmount))
            .FirstOrDefaultAsync() ?? 0m;

    public async Task<List<Suggestion>> GetActivePartnerOptionsAsync() =>
        await Context.IntMgrPartnerPairings
            .Where(p => p.Status == "Active")
            .Select(p => new Suggestion
            {
                Id = p.Id,
                Text = p.PartnerTenantName
            })
            .ToListAsync();

    public async Task<bool> IsPartnerJobAsync(int jobId) =>
        await Context.IsPartnerJobAsync(jobId);

    public async Task<bool> IsOutboundPartnerJobAsync(int jobId) =>
        await Context.IsOutboundPartnerJobAsync(jobId);

    public new async Task<bool> IsJobArchived(int jobId)
        => await base.IsJobArchived(jobId);

    public async Task<ArchivedCourierChangeEligibility> GetArchivedCourierChangeEligibilityAsync(int jobId)
    {
        var isInvoiced = await IsArchivedJobInvoicedAsync(jobId);
        return await Context.TucJobArchives
            .Where(j => j.UcjbId == jobId)
            .Select(j => new ArchivedCourierChangeEligibility(
                isInvoiced,
                j.CourierSettlementBatchId != null,
                j.UcjbJobDone,
                j.UcjbCourierId,
                j.UcjbCourier != null ? j.UcjbCourier.UccrName + " " + j.UcjbCourier.UccrSurname : null))
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Which editable surfaces of a split parent's price breakdown are still open
    /// (docs/pricing/job-splitting-price-breakdown.md §7.5). Invoiced-ness and
    /// per-leg settlement both live only on TucJobArchive, never live TucJob — a leg
    /// with no archive row yet is structurally never settled, so it's simply unlocked.
    /// </summary>
    public async Task<SplitPricingLockState> GetSplitPricingLockStateAsync(int parentJobId)
    {
        var legIds = await Context.TucJobs
            .Where(j => j.ParentId == parentJobId && j.UcjbId != parentJobId && !j.UcjbVoid)
            .Select(j => j.UcjbId)
            .Union(Context.TucJobArchives
                .Where(j => j.ParentId == parentJobId && j.UcjbId != parentJobId)
                .Select(j => j.UcjbId))
            .ToListAsync();

        var isParentInvoiced = await IsArchivedJobInvoicedAsync(parentJobId);

        var revenueLockReason = isParentInvoiced ? "Invoiced" : null;
        var shareLocked = isParentInvoiced;
        var shareLockReason = revenueLockReason;

        var perLegCostLocks = new Dictionary<int, SplitPricingLegCostLock>();
        if (legIds.Count > 0)
        {
            var legSettlements = await Context.TucJobArchives
                .Where(j => legIds.Contains(j.UcjbId))
                .Select(j => new { j.UcjbId, j.CourierSettlementBatchId })
                .ToListAsync();

            var batchIds = legSettlements
                .Where(l => l.CourierSettlementBatchId.HasValue)
                .Select(l => l.CourierSettlementBatchId!.Value)
                .Distinct()
                .ToList();

            var batchDates = batchIds.Count > 0
                ? await Context.CourierSettlementBatches
                    .Where(b => batchIds.Contains(b.Id))
                    .ToDictionaryAsync(b => b.Id, b => b.Created)
                : new Dictionary<int, DateTime>();

            foreach (var legId in legIds)
            {
                var batchId = legSettlements.FirstOrDefault(l => l.UcjbId == legId)?.CourierSettlementBatchId;
                if (batchId is not { } settledBatchId)
                {
                    perLegCostLocks[legId] = new SplitPricingLegCostLock(false, null);
                    continue;
                }

                var reason = batchDates.TryGetValue(settledBatchId, out var settledOn)
                    ? $"Settled {settledOn.ToString("d MMM", CultureInfo.InvariantCulture)}"
                    : "Settled";
                perLegCostLocks[legId] = new SplitPricingLegCostLock(true, reason);
                shareLocked = true;
                shareLockReason ??= reason;
            }
        }

        return new SplitPricingLockState(
            isParentInvoiced, revenueLockReason, shareLocked, shareLockReason, perLegCostLocks);
    }

    /// <summary>
    /// The parent's own price items plus every leg's derived allocation, for the split-parent
    /// grid (docs/pricing/job-splitting-price-breakdown.md §3) — this is the one view every split
    /// job (parent or child) is shown, so a job with no PricingBreakdownAllocation rows yet (split
    /// before this feature shipped) gets an equal-share split computed on read rather than a null.
    /// That computed split is never persisted — it's written for real only if/when the user edits
    /// and saves, via the normal UpdateSplitPricingBreakdownAsync path (an archived parent can only
    /// be saved once it has persisted allocation rows). Returns null only when the job isn't a split parent, or
    /// has no pricing items or no legs to show at all.
    /// </summary>
    public async Task<SplitPricingBreakdownDto> GetSplitPricingBreakdownAsync(int jobId, bool isArchived = false)
    {
        // The split grid is the tenant's revenue / cost / margin per leg. A network partner gets null
        // here, which sends the client down the flat breakdown path — and that path returns their pay.
        if (Context.CurrentIsNetworkPartner)
        {
            return null;
        }

        if (!await IsSplitParentAsync(jobId, isArchived))
        {
            return null;
        }

        var parentItems = isArchived
            ? await Context.PricingBreakdownArchives
                .Where(p => p.JobId == jobId && p.ChildJobId == null)
                .OrderBy(p => p.PricingBreakdownId)
                .Select(p => new SplitPricingParentItemRow(p.PricingBreakdownId, p.ChargeName, p.ChargeAmount,
                    p.CostAmount, p.IsAccessorial))
                .ToListAsync()
            : await Context.PricingBreakdowns
                .Where(p => p.JobId == jobId && p.ChildJobId == null)
                .OrderBy(p => p.PricingBreakdownId)
                .Select(p => new SplitPricingParentItemRow(p.PricingBreakdownId, p.ChargeName, p.ChargeAmount,
                    p.CostAmount, p.IsAccessorial))
                .ToListAsync();

        if (parentItems.Count == 0)
        {
            return null;
        }

        var itemIds = parentItems.Select(p => p.PricingBreakdownId).ToList();
        var allocations = isArchived
            ? await Context.PricingBreakdownAllocationArchives
                .Where(a => itemIds.Contains(a.ParentPricingBreakdownId))
                .Select(a => new SplitPricingAllocationRow(a.ParentPricingBreakdownId, a.LegJobId, a.SharePercent,
                    a.ChargeAmount, a.CostAmount, a.CostOverride))
                .ToListAsync()
            : await Context.PricingBreakdownAllocations
                .Where(a => itemIds.Contains(a.ParentPricingBreakdownId))
                .Select(a => new SplitPricingAllocationRow(a.ParentPricingBreakdownId, a.LegJobId, a.SharePercent,
                    a.ChargeAmount, a.CostAmount, a.CostOverride))
                .ToListAsync();

        List<int> legIds;
        if (isArchived)
        {
            legIds = await GetArchivedSplitCurrentLegIdsAsync(jobId);
            var fullyCovered = legIds.Count > 0 && itemIds.Count > 0
                                                && allocations.Count(a => legIds.Contains(a.LegJobId)) ==
                                                itemIds.Count * legIds.Count;
            if (!fullyCovered)
            {
                var fallbackShareByLeg = await GetArchivedLegAmountSharesAsync(legIds);
                allocations = SynthesizeEqualSplitAllocations(parentItems, legIds, fallbackShareByLeg);
                if (allocations.Count == 0)
                {
                    return null;
                }
            }
        }
        else
        {
            if (allocations.Count == 0)
            {
                var liveLegIds = await Context.TucJobs
                    .Where(j => j.ParentId == jobId && j.UcjbId != jobId && !j.UcjbVoid)
                    .OrderBy(j => j.Sequence)
                    .Select(j => j.UcjbId)
                    .ToListAsync();
                allocations = SynthesizeEqualSplitAllocations(parentItems, liveLegIds);
                if (allocations.Count == 0)
                {
                    return null;
                }
            }

            legIds = allocations.Select(a => a.LegJobId).Distinct().ToList();
        }

        var legJobs = isArchived
            ? await GetArchivedSplitLegJobsAsync(legIds)
            : await Context.TucJobs
                .Where(j => legIds.Contains(j.UcjbId))
                .OrderBy(j => j.Sequence)
                .Select(j => new SplitPricingLegJobRow(
                    j.UcjbId, j.UcjbNumber,
                    j.UcjbCourier != null ? j.UcjbCourier.UccrName + " " + j.UcjbCourier.UccrSurname : null))
                .ToListAsync();

        var lockState = await GetSplitPricingLockStateAsync(jobId);

        var allocationsByItem = allocations.ToLookup(a => a.ParentPricingBreakdownId);
        var allocationsByLeg = allocations.ToLookup(a => a.LegJobId);

        var items = parentItems.Select(item =>
        {
            var itemAllocations = allocationsByItem[item.PricingBreakdownId].ToList();

            var derivedCosts = item.CostAmount.HasValue
                ? PricingBreakdownAllocationCalculator.DistributeAmount(
                    item.CostAmount.Value, [.. itemAllocations.Select(a => a.SharePercent / 100m)])
                : null;

            return new SplitPricingBreakdownItemDto
            {
                PricingBreakdownId = item.PricingBreakdownId,
                Name = item.ChargeName,
                Revenue = item.ChargeAmount,
                IsAccessorial = item.IsAccessorial,
                Allocations =
                [
                    .. itemAllocations
                        .Select((a, i) => new SplitPricingBreakdownAllocationDto
                        {
                            LegJobId = a.LegJobId,
                            SharePercent = a.SharePercent,
                            Revenue = a.ChargeAmount,
                            Cost = a.CostAmount,
                            CostOverride = a.CostOverride,
                            DerivedCost = derivedCosts?[i]
                        })
                ]
            };
        }).ToList();

        var totalRevenue = parentItems.Sum(p => p.ChargeAmount);
        var totalCost = allocations.Sum(a => a.CostAmount ?? 0m);
        var grossProfit = totalRevenue - totalCost;

        var legs = legJobs.Select(leg =>
        {
            var legAllocations = allocationsByLeg[leg.UcjbId].ToList();
            var legRevenue = legAllocations.Sum(a => a.ChargeAmount);
            var legCost = legAllocations.Sum(a => a.CostAmount ?? 0m);
            var costLock =
                lockState.PerLegCostLocks.GetValueOrDefault(leg.UcjbId, new SplitPricingLegCostLock(false, null));

            return new SplitPricingBreakdownLegDto
            {
                JobId = leg.UcjbId,
                JobNumber = leg.UcjbNumber,
                DriverName = leg.DriverName,
                SharePercent = totalRevenue > 0 ? legRevenue / totalRevenue * 100m : 0m,
                Revenue = legRevenue,
                Cost = legCost,
                MarginPercent = legRevenue > 0 ? (legRevenue - legCost) / legRevenue * 100m : 0m,
                CostLocked = costLock.Locked,
                CostLockReason = costLock.Reason
            };
        }).ToList();

        return new SplitPricingBreakdownDto
        {
            JobId = jobId,
            IsArchived = isArchived,
            TotalRevenue = totalRevenue,
            TotalCost = totalCost,
            GrossProfit = grossProfit,
            MarginPercent = totalRevenue > 0 ? grossProfit / totalRevenue * 100m : 0m,
            Items = items,
            Legs = legs,
            Locks = new SplitPricingLockStateDto
            {
                RevenueLocked = lockState.RevenueLocked,
                RevenueLockReason = lockState.RevenueLockReason,
                ShareLocked = lockState.ShareLocked,
                ShareLockReason = lockState.ShareLockReason
            }
        };
    }

    public new async Task<IReadOnlyList<MultiSuggestion>> GetRelatedJobsMultiSelectListAsync(int jobId, bool isArchived,
        bool isBulkJob = false)
        => await base.GetRelatedJobsMultiSelectListAsync(jobId, isArchived, isBulkJob);

    public new async Task<int?> GetJobParentIdAsync(int jobId)
        => await base.GetJobParentIdAsync(jobId);

    public new async Task<Dictionary<int, JobCurrentAmountInfo>> GetJobCurrentAmountsAsync(IReadOnlyList<int> jobIds)
        => await base.GetJobCurrentAmountsAsync(jobIds);

    public async Task<Dictionary<int, BulkPriceTarget>> GetBulkPriceTargetsAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds is null or { Count: 0 })
        {
            return [];
        }

        var live = await Context.TucJobs
            .Where(j => jobIds.Contains(j.UcjbId))
            .Select(j => new BulkPriceTarget(j.UcjbId, j.UcjbNumber, j.UcjbAmount ?? 0, false, j.UcjbLocked == true))
            .ToListAsync();
        var result = live.ToDictionary(j => j.JobId);

        var missing = jobIds.Where(id => !result.ContainsKey(id)).ToList();
        if (missing.Count == 0)
        {
            return result;
        }

        var archived = await Context.TucJobArchives
            .Where(j => missing.Contains(j.UcjbId))
            .Select(j => new BulkPriceTarget(j.UcjbId, j.UcjbNumber, j.UcjbAmount ?? 0, true, j.UcjbLocked == 1 && j.UcjbInvoiceNo.HasValue))
            .ToListAsync();
        foreach (var job in archived)
        {
            result[job.JobId] = job;
        }

        return result;
    }

    public async Task<Dictionary<int, DateTime?>> GetJobCompletionTimesAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds is null or { Count: 0 })
        {
            return new Dictionary<int, DateTime?>();
        }

        return await Context.TucJobs
            .Where(j => jobIds.Contains(j.UcjbId))
            .Select(j => new { j.UcjbId, j.UcjbComplTime })
            .ToDictionaryAsync(x => x.UcjbId, x => x.UcjbComplTime);
    }

    public async Task<IReadOnlyList<RestorePodDetail>> GetRestorePodDetailsAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds is null or { Count: 0 })
        {
            return [];
        }

        return await Context.TucJobs
            .Where(j => jobIds.Contains(j.UcjbId))
            .Select(j => new RestorePodDetail
            {
                JobId = j.UcjbId,
                PodName = j.UcjbPodname,
                CompletedTime = j.UcjbComplTime
            })
            .ToListAsync();
    }

    private static PodState CapturePod(TucJob j) => new(j.UcjbJobDone, j.UcjbPodname, j.UcjbComplTime,
        j.DeliverToLeaveId, j.DeliverToPrivateBusiness, j.DeliverySignature, j.DeliveryPhoto, j.UcjbStatus);

    private static void ApplyPod(TucJob j, PodState s)
    {
        var becameDone = s.Done && !j.UcjbJobDone;
        j.UcjbJobDone = s.Done;
        j.UcjbPodname = s.PodName;
        j.UcjbComplTime = s.ComplTime;
        j.DeliverToLeaveId = s.LeaveId;
        j.DeliverToPrivateBusiness = s.PrivateBusiness;
        j.DeliverySignature = s.Signature;
        j.DeliveryPhoto = s.Photo;
        j.UcjbStatus = s.Status;
        if (becameDone)
        {
            j.InternalStatus = (int)InternalJobStatus.Reprice;
        }
    }

    /// <summary>
    /// A linehaul family's parent carries the client-facing addresses, but the driver works the legs:
    /// the delivery address belongs to the final-mile leg, the pickup address to the linehaul pickup
    /// leg. Without this a parent edit leaves the leg pointing at the old address. Only open legs are
    /// rewritten, so completed or voided work keeps its record; middle LH legs are depot-to-depot and
    /// never take the client's address.
    /// </summary>
    private async Task CascadeAddressToFamilyLegAsync(
        UpdateAddressRequest request,
        JobLegRole targetRole,
        Func<UpdateAddressRequest, Task> updateLeg)
    {
        var candidates = await Context.TucJobs
            .Where(j => j.ParentId == request.JobId && j.UcjbId != request.JobId
                                                    && !j.UcjbVoid && !j.UcjbJobDone)
            .Select(j => new { j.UcjbId, j.UcjbNumber })
            .ToListAsync();

        foreach (var leg in candidates.Where(l => JobLegRoles.FromJobNumber(l.UcjbNumber) == targetRole))
        {
            await updateLeg(new UpdateAddressRequest { JobId = leg.UcjbId, Address = request.Address });
        }
    }

    private static bool IsActiveLine(TucJobItem item) => (item.ItemStatus ?? 0) == (byte)JobItemStatus.Active;

    /// <summary>
    /// Readers order lines by SortOrder (unset last), then ItemID; keep in step with the JobMappings projections.
    /// </summary>
    private static IOrderedEnumerable<TucJobItem> InDisplayOrder(IEnumerable<TucJobItem> lines) =>
        lines.OrderBy(i => i.SortOrder == null).ThenBy(i => i.SortOrder).ThenBy(i => i.ItemId);

    /// <summary>
    /// The scope's order after a save: the submitted lines as sent, with each kept-but-unsubmitted (flagged)
    /// line straight after the line it followed before (<paramref name="previousLines"/> is in display order),
    /// or first when nothing before it survives. Empty when that matches what readers already see, so an
    /// unchanged save writes nothing.
    /// </summary>
    private static List<(TucJobItem Line, int SortOrder)> PlanSortOrder(IReadOnlyList<TucJobItem> submitted,
        IReadOnlyList<TucJobItem> previousLines, IReadOnlySet<TucJobItem> keptUnsubmitted)
    {
        var ordered = submitted.ToList();
        var submittedSet = submitted.ToHashSet();
        TucJobItem anchor = null;
        foreach (var line in previousLines)
        {
            if (keptUnsubmitted.Contains(line))
                ordered.Insert(anchor == null ? 0 : ordered.IndexOf(anchor) + 1, line);
            else if (!submittedSet.Contains(line))
                continue;
            anchor = line;
        }

        return InDisplayOrder(ordered).SequenceEqual(ordered)
            ? []
            : ordered.Select((line, index) => (line, index + 1)).ToList();
    }

    /// <summary>
    /// Writes SortOrder for existing lines in one statement per chunk: tucJobItems' totals trigger runs per
    /// statement, and SaveChanges would issue one UPDATE per line. No LINQ form sets a per-row value in one UPDATE.
    /// </summary>
    private async Task WriteSortOrderAsync(int jobId, IReadOnlyList<(int ItemId, int SortOrder)> sortOrders)
    {
        foreach (var chunk in sortOrders.Chunk(500))
        {
            var parameters = new List<object> { jobId };
            var cases = new List<string>();
            foreach (var (itemId, sortOrder) in chunk)
            {
                cases.Add($"WHEN {{{parameters.Count}}} THEN {{{parameters.Count + 1}}}");
                parameters.Add(itemId);
                parameters.Add(sortOrder);
            }

            var itemIds = string.Join(", ", chunk.Select((_, i) => $"{{{1 + 2 * i}}}"));
            await Context.Database.ExecuteSqlRawAsync(
                $"UPDATE tucJobItems SET SortOrder = CASE ItemID {string.Join(" ", cases)} END " +
                $"WHERE JobID = {{0}} AND ItemID IN ({itemIds})",
                parameters);
        }
    }

    /// <summary>
    /// Pairs each submitted parcel with the line it edits. A parcel with an ItemId (the dialog sends one for
    /// every parcel it loaded) takes that line. Otherwise a parcel with a barcode takes the line with that
    /// barcode (re-activating it if it was flagged). When the caller sent ItemIds, any other parcel is new;
    /// callers that don't send them fall back to giving the rest the remaining active lines in display order,
    /// where a barcoded parcel never takes a line that has a different barcode - that line was removed, and
    /// a new line is added instead. A null entry means "insert".
    /// </summary>
    private static TucJobItem[] MatchParcelsToLines(IReadOnlyList<ParcelDimensions> parcels, List<TucJobItem> lines)
    {
        var matched = new TucJobItem[parcels.Count];
        var unmatched = lines.ToList();

        for (var index = 0; index < parcels.Count; index++)
        {
            var itemId = parcels[index].ItemId;
            if (itemId == null) continue;
            var line = unmatched.FirstOrDefault(i => i.ItemId == itemId);
            if (line == null) continue;
            matched[index] = line;
            unmatched.Remove(line);
        }

        for (var index = 0; index < parcels.Count; index++)
        {
            if (matched[index] != null) continue;
            var barcode = parcels[index].Barcode;
            if (string.IsNullOrEmpty(barcode)) continue;
            var line = unmatched.FirstOrDefault(i => i.Barcode == barcode);
            if (line == null) continue;
            matched[index] = line;
            unmatched.Remove(line);
        }

        if (parcels.Any(p => p.ItemId != null)) return matched;

        var submittedBarcodes = parcels.Select(p => p.Barcode).Where(b => !string.IsNullOrEmpty(b)).ToHashSet();
        for (var index = 0; index < parcels.Count; index++)
        {
            if (matched[index] != null) continue;
            var parcelHasBarcode = !string.IsNullOrEmpty(parcels[index].Barcode);
            var line = unmatched.FirstOrDefault(i => IsActiveLine(i) &&
                (string.IsNullOrEmpty(i.Barcode) || (!parcelHasBarcode && !submittedBarcodes.Contains(i.Barcode))));
            if (line == null) continue;
            matched[index] = line;
            unmatched.Remove(line);
        }

        return matched;
    }

    /// <summary>
    /// Totals item lines for the job-row columns: units = SUM(Items), weight = SUM(Items * Weight)
    /// (line Weight is per unit).
    /// </summary>
    private static async Task<(short Qty, double Weight)> SumItemLinesAsync(IQueryable<ItemLine> lines)
    {
        var qty = await lines.SumAsync(l => (int?)l.Items) ?? 0;
        var weight = await lines.SumAsync(l => (double?)(l.Items * l.Weight)) ?? 0;
        return ((short)qty, weight);
    }

    /// <summary>
    /// Decides how far a void reaches. A linehaul leg is voided on its own: dropping an LHP or LH
    /// portion is routine — the client delivered it themselves, or it travelled on another booked run
    /// — and must not take the parent and the other legs with it. Voiding the final-mile DEL leg is
    /// scoped the same way whenever upstream freight has already been collected, so the work that has
    /// actually run keeps its record and its revenue.
    /// </summary>
    private async Task<IReadOnlyList<int>> ResolveJobsToVoidAsync(VoidJobRequest data)
    {
        var job = await Context.TucJobs
            .Where(j => j.UcjbId == data.JobId)
            .Select(j => new { j.UcjbNumber })
            .FirstOrDefaultAsync();

        var role = JobLegRoles.FromJobNumber(job?.UcjbNumber);

        if (role is JobLegRole.LinehaulPickup or JobLegRole.Linehaul)
        {
            Log.Information(
                "Voiding linehaul leg {JobId} ({JobNumber}) on its own — the rest of the family is unaffected",
                data.JobId, job?.UcjbNumber);
            return [data.JobId];
        }

        var liveParentId = await Context.GetJobParentIdAsync(data.JobId);
        if (role == JobLegRole.FinalMileDelivery && liveParentId is { } parentId)
        {
            var upstreamAlreadyMoving = await Context.TucJobs
                .Where(LiveJobFamily.ChildOf(Context, parentId))
                .Where(j => j.UcjbId != data.JobId && !j.UcjbVoid)
                .Select(j => new { j.UcjbNumber, j.PickUpTime })
                .ToListAsync();

            if (upstreamAlreadyMoving.Any(leg =>
                    JobLegRoles.IsLinehaul(leg.UcjbNumber) && leg.PickUpTime.HasValue))
            {
                Log.Warning(
                    "Voiding final-mile leg {JobId} ({JobNumber}) on its own — an upstream linehaul leg "
                    + "has already been picked up, so the family is left standing",
                    data.JobId, job.UcjbNumber);
                return [data.JobId];
            }
        }

        return data.VoidSingleJobOnly
            ? await GetJobWithChildrenAsync(data.JobId)
            : await GetAllRelatedJobIdsIncludingParentAsync(data.JobId);
    }

    private Task<bool> IsArchivedJobInvoicedAsync(int jobId) =>
        Context.TucJobArchives.Where(j => j.UcjbId == jobId).Select(IsArchivedJobInvoiced).FirstOrDefaultAsync();

    /// <summary>
    /// An even split across <paramref name="legIds"/>, computed in memory (never persisted) for a
    /// split parent whose persisted allocation rows are missing or incomplete — display only; the
    /// real rows get seeded on the next save via <see cref="UpdateSplitPricingBreakdownAsync"/>.
    /// </summary>
    private static List<SplitPricingAllocationRow> SynthesizeEqualSplitAllocations(
        List<SplitPricingParentItemRow> parentItems, List<int> legIds,
        Dictionary<int, decimal> shareByLeg = null)
    {
        if (legIds.Count == 0)
        {
            return [];
        }

        var equalShare = 100m / legIds.Count;
        var shares = legIds
            .Select(legId =>
                shareByLeg is not null && shareByLeg.TryGetValue(legId, out var share) ? share : equalShare)
            .ToList();
        var fractions = shares.Select(s => s / 100m).ToList();

        var synthesized = new List<SplitPricingAllocationRow>();
        foreach (var item in parentItems)
        {
            var revenues = PricingBreakdownAllocationCalculator.DistributeAmount(item.ChargeAmount, fractions);
            var costs = item.CostAmount.HasValue
                ? PricingBreakdownAllocationCalculator.DistributeAmount(item.CostAmount.Value, fractions)
                : null;

            for (var i = 0; i < legIds.Count; i++)
            {
                synthesized.Add(new SplitPricingAllocationRow(
                    item.PricingBreakdownId, legIds[i], shares[i], revenues[i], costs?[i], CostOverride: null));
            }
        }

        return synthesized;
    }

    /// <summary>
    /// Leg job numbers and driver names for archived legs — <see cref="TucJobArchive"/> has no
    /// <c>UcjbCourier</c> navigation property (unlike the live <see cref="TucJob"/>), so the
    /// driver name needs a separate lookup against <see cref="TucCourier"/>.
    /// </summary>
    private async Task<List<SplitPricingLegJobRow>> GetArchivedSplitLegJobsAsync(List<int> legIds)
    {
        var legs = await Context.TucJobArchives
            .Where(j => legIds.Contains(j.UcjbId))
            .OrderBy(j => j.Sequence)
            .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbCourierId })
            .ToListAsync();

        var courierIds = legs.Where(l => l.UcjbCourierId.HasValue)
            .Select(l => l.UcjbCourierId!.Value).Distinct().ToList();
        // The legs above came through the job filter, so they are the caller's to see: their couriers' names show even when
        // a courier belongs to another branch (only the branch list filter is dropped).
        var courierNames = await Context.TucCouriers
            .IgnoreQueryFilters([DespatchContext.BranchCouriersFilter])
            .Where(c => courierIds.Contains(c.UccrId))
            .ToDictionaryAsync(c => c.UccrId, c => c.UccrName + " " + c.UccrSurname);

        return legs
            .Select(l => new SplitPricingLegJobRow(
                l.UcjbId, l.UcjbNumber,
                l.UcjbCourierId.HasValue && courierNames.TryGetValue(l.UcjbCourierId.Value, out var name)
                    ? name
                    : null))
            .ToList();
    }

    /// <summary>
    /// Filters archived jobs down to those with no live row of the same id. Archiving is performed
    /// by legacy SQL outside this codebase, so nothing guarantees the two tables are exclusive;
    /// live-precedence matches MergePreferLive in the price-detail report.
    /// </summary>
    /// <param name="archivedJobs">Archived-job query to filter.</param>
    /// <param name="liveJobs">Live-job set from the <em>same</em> context, so the exclusion
    /// translates to a single NOT EXISTS rather than a client-side round trip.</param>
    private static IQueryable<TucJobArchive> ExcludeLiveDuplicates(
        IQueryable<TucJobArchive> archivedJobs,
        IQueryable<TucJob> liveJobs) =>
        archivedJobs.Where(a => !liveJobs.Any(live => live.UcjbId == a.UcjbId));

    /// <summary>
    /// Resolves the display name of the Void status from the lookup table, falling back to the
    /// enum name if the row is missing so exports never surface a blank status for a voided job.
    /// </summary>
    private static async Task<string> GetVoidStatusNameAsync(DespatchContext context) =>
        await context.TucJobStatuses
            .Where(s => s.UcjsId == (int)JobStatus.Void)
            .Select(s => s.UcjsName)
            .FirstOrDefaultAsync() ?? nameof(JobStatus.Void);

    /// <summary>
    /// Restores the given jobs back onto the dispatch board (the C# replacement for the legacy
    /// uspRestoreJobs proc). Per job, it un-assigns the courier, agent and network partner, clears dispatch/paging/completion
    /// state, resets the status to New and internal status to New Jobs, and re-shows the job via
    /// DisplayInDespatch = 1. Completed jobs are restored too (the operator confirms that in the
    /// UI). The POD name is cleared so the job re-enters the DESWEB_qryDespatch board view, which
    /// excludes any job that still carries a UcjbPodname. The courier device is notified via
    /// UTL_stpJob_RestoreDevice (before the courier is nulled) and the courier's clear-list area
    /// order is recomputed, preserving the proc's side effects.
    /// </summary>
    private async Task RestoreJobsCoreAsync(IReadOnlyList<int> jobIds)
    {
        if (jobIds is null or { Count: 0 })
        {
            return;
        }

        Log.Information(
            "RestoreJobsCore starting for {RequestedCount} requested job(s) {RequestedJobIds}",
            jobIds.Count, string.Join(",", jobIds));

        await InternationalHoldRules.EnsureReleasableAsync(Context, jobIds);

        var jobs = await Context.TucJobs
            .Where(j => jobIds.Contains(j.UcjbId))
            .Select(j => new
            {
                j.UcjbId,
                j.UcjbCourierId,
                j.ParentId,
                j.UcjbDispId,
                j.UcjbJobDone,
                j.UcjbVoid,
                j.UcjbAmount,
                InternationalService = j.UcjbSpeedNavigation != null && j.UcjbSpeedNavigation.InternationalService,
                AgentName = j.Agent != null ? j.Agent.UcagName : null,
                NetworkPartnerName = j.NpAgent != null ? j.NpAgent.UcagName : null,
                OnClientDriverAgent = j.NpAgent != null && j.NpAgent.AgentKind == AgentKinds.ClientDriver
            })
            .ToListAsync();

        var missingJobIds = jobIds.Where(id => jobs.All(j => j.UcjbId != id)).ToList();
        if (missingJobIds.Count > 0)
        {
            Log.Warning(
                "RestoreJobsCore: {MissingCount} requested job(s) {MissingJobIds} were not found in TucJobs and will be skipped (likely archived)",
                missingJobIds.Count, string.Join(",", missingJobIds));
        }

        Log.Information("RestoreJobsCore loaded {FoundCount} job(s) from TucJobs to evaluate for restore",
            jobs.Count);

        var callerIsAgentScoped = Context.CurrentIsAgentScoped;

        foreach (var job in jobs)
        {
            // A client driver job keeps its agent whoever restores it, or it drops off the customer's own board.
            var keepNetworkPartner = callerIsAgentScoped || job.OnClientDriverAgent;

            Log.Information(
                "RestoreJobsCore evaluating job {JobId}: JobDone={JobDone}, Void={Void}, CourierId={CourierId}, DispId={DispId}, ParentId={ParentId}",
                job.UcjbId, job.UcjbJobDone, job.UcjbVoid, job.UcjbCourierId, job.UcjbDispId, job.ParentId);

            if (job.UcjbDispId == MultiLegDispatcherId && (job.ParentId ?? 0) != 0)
            {
                var parentRelationshipTypeId = await Context.TucJobs
                    .Where(j => j.UcjbId == job.ParentId)
                    .Select(j => j.JobRelationshipTypeId)
                    .FirstOrDefaultAsync();

                if (parentRelationshipTypeId is not null &&
                    SharedDispatcherRelationshipTypes.Contains(parentRelationshipTypeId.Value))
                {
                    await Context.TucJobs
                        .Where(j => j.ParentId == job.ParentId)
                        .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.UcjbDispId, (int?)null));
                }
            }

            await Context.Procedures.UTL_stpJob_RestoreDeviceAsync(job.UcjbId);

            var restoredStatus = InternationalHoldRules.RestoreStatus(job.UcjbVoid, job.UcjbAmount, job.InternationalService);

            await Context.TucJobs
                .Where(j => j.UcjbId == job.UcjbId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.UcjbStatus, restoredStatus)
                    .SetProperty(j => j.UcjbJobDone, false)
                    .SetProperty(j => j.UcjbVoid, false)
                    .SetProperty(j => j.UcjbCourierId, (int?)null)
                    .SetProperty(j => j.UcjbDispDate, (DateTime?)null)
                    .SetProperty(j => j.UcjbDispTime, (DateTime?)null)
                    .SetProperty(j => j.UcjbPaged, false)
                    .SetProperty(j => j.UcjbPagedTime, (DateTime?)null)
                    .SetProperty(j => j.UcjbComplTime, (DateTime?)null)
                    .SetProperty(j => j.PickUpTime, (DateTime?)null)
                    .SetProperty(j => j.PickupArrivalTime, (DateTime?)null)
                    .SetProperty(j => j.DeliveryArrivalTime, (DateTime?)null)
                    .SetProperty(j => j.UcjbMobileSend, false)
                    .SetProperty(j => j.AutoDespatch, false)
                    .SetProperty(j => j.DisplayInDespatch, true)
                    .SetProperty(j => j.PickRunOrder, (byte?)null)
                    .SetProperty(j => j.DropRunOrder, (byte?)null)
                    .SetProperty(j => j.DesCheck, false)
                    .SetProperty(j => j.FdcourierId, (int?)null)
                    .SetProperty(j => j.FirstJob, false)
                    .SetProperty(j => j.InternalStatus, (int)InternalJobStatus.NewJobs)
                    .SetProperty(j => j.UcjbPodname, (string)null)
                    .ClearAgentAssignments(keepNetworkPartner));

            if (job.AgentName != null)
            {
                await SaveNoteAsync(job.UcjbId, $"Agent {job.AgentName} unassigned",
                    noteType: NoteType.AgentUpdate);
            }

            if (job.NetworkPartnerName != null && !keepNetworkPartner)
            {
                await SaveNoteAsync(job.UcjbId, $"Network partner {job.NetworkPartnerName} unassigned",
                    noteType: NoteType.AgentUpdate);
            }

            Log.Information(
                "RestoreJobsCore restored job {JobId} to New/NewJobs (courier cleared, completion/dispatch state reset; POD name cleared so the job re-enters the dispatch view)",
                job.UcjbId);

            if (job.UcjbCourierId is { } courierId)
            {
                await courierRepository.ResetClearListAreaOrderAsync(courierId);
            }
        }

        Log.Information("RestoreJobsCore finished for requested job(s) {RequestedJobIds}",
            string.Join(",", jobIds));
    }

    /// <summary>
    /// Maps a quick-add <see cref="JobCreateViewModel"/> (plus the resolved staff, job number and
    /// speed text) onto the <see cref="CreateMinimalTucJobInputModel"/> consumed by the proc.
    /// Pure/static so the mapping is unit-testable without a database.
    /// </summary>
    internal static CreateMinimalTucJobInputModel BuildQuickAddInputModel(
        JobCreateViewModel request, Suggestion staffInfo, string jobNumber, string speedText, DateTime now) =>
        new()
        {
            JobNumber = jobNumber,
            FromAddress = request.PickUpAddress,
            ToAddress = request.DeliveryAddress,
            BookedBy = staffInfo.Text,
            ClientId = request.ClientId,
            AgentCourierId = null,
            Speed = speedText,
            SpeedId = request.SpeedId,
            Amount = request.Charge,
            Reference = request.RefA,
            ReferenceB = request.RefB,
            Notes = request.JobNotes,
            TenantCurrentTime = now,
            LoggedInContactId = staffInfo.Id,
            FromContactName = request.FromContactName,
            ToContactName = request.DeliverToContact,
            PickupNotes = request.PickupNotes,
            DeliveryNotes = request.DeliveryNotes,
            PickUpLatitude = request.PickUpAddress?.Latitude,
            PickUpLongitude = request.PickUpAddress?.Longitude,
            DeliveryLatitude = request.DeliveryAddress?.Latitude,
            DeliveryLongitude = request.DeliveryAddress?.Longitude,
            Pickup = request.Date.DateTime,
            Hold = false
        };

    private async Task<int> InsertQuickAddJobViaProcAsync(
        CreateMinimalTucJobInputModel data, CancellationToken cancellationToken = default)
    {
        var jobIdParam = new OutputParameter<int?>();
        var messageParam = new OutputParameter<string>();
        var returnValueParam = new OutputParameter<int>();

        await Context.Procedures.DD_stpJob_InsertExceleratorAsync(
            bookedBy: data.BookedBy,
            fromAddress: data.FromAddress?.FullAddress,
            fromStreet: data.FromAddress != null
                ? (data.FromAddress.AddressLine3 + " " + data.FromAddress.AddressLine4).Trim()
                : null,
            fromBuilding: data.FromAddress?.AddressLine2,
            fromCompany: data.FromAddress?.AddressLine1,
            fromCity: data.FromAddress?.AddressLine5,
            fromState: data.FromAddress?.AddressLine6,
            fromZipCode: data.FromAddress != null ? SafeParseZipCode(data.FromAddress.AddressLine7) : null,
            fromCountry: null,
            speed: data.Speed,
            speedID: data.SpeedId,
            toAddress: data.ToAddress?.FullAddress,
            toStreet: data.ToAddress != null
                ? (data.ToAddress.AddressLine3 + " " + data.ToAddress.AddressLine4).Trim()
                : null,
            toBuilding: data.ToAddress?.AddressLine2,
            toCompany: data.ToAddress?.AddressLine1,
            toCity: data.ToAddress?.AddressLine5,
            toState: data.ToAddress?.AddressLine6,
            toZipCode: data.ToAddress != null ? SafeParseZipCode(data.ToAddress.AddressLine7) : null,
            toCountry: null,
            toAddressType: data.ToAddressType,
            referenceA: data.Reference,
            referenceB: data.ReferenceB,
            vehicleSizeID: data.VehicleSizeId,
            totalWeight: null,
            totalDistance: null,
            @return: null,
            courierNotes: data.Notes,
            clientNotes: data.Notes,
            pickupNotes: data.PickupNotes,
            deliveryNotes: data.DeliveryNotes,
            fromContactName: data.FromContactName,
            fromPhoneNumber: data.FromPhoneNumber,
            toContactName: data.ToContactName,
            toPhoneNumber: data.ToPhoneNumber,
            type: data.Type,
            pickUpFrom: null,
            quantity: null,
            leaveNotHome: null,
            jobNotificationType: data.JobNotificationType,
            jobNotificationEmail: data.JobNotificationEmail,
            jobNotificationMobile: data.JobNotificationMobile,
            toAddressCode: null,
            fromAddressCode: null,
            clientID: data.ClientId,
            time: data.TenantCurrentTime,
            hold: data.Hold,
            fixedAmount: data.Amount,
            agentAmount: null,
            agentCourierID: data.AgentCourierId,
            fuelSurchargeAmount: data.FuelSurchargeAmount,
            ourRef: data.OurRef,
            pickUpLatitude: SafeDecimalToString(data.PickUpLatitude),
            pickUpLongitude: SafeDecimalToString(data.PickUpLongitude),
            deliveryLatitude: SafeDecimalToString(data.DeliveryLatitude),
            deliveryLongitude: SafeDecimalToString(data.DeliveryLongitude),
            pickup: null,
            dropoff: null,
            privateRes: data.PrivateRes,
            truckStartTime: null,
            truckHours: null,
            jobNumber: data.JobNumber,
            storageState: null,
            deliveryState: null,
            sourceId: (int)JobSource.DespatchWeb,
            totalPallets: data.TotalPallets,
            extraStopOffs: null,
            dryIceWeight: data.DryIceWeight,
            cubic: data.Cubic,
            pickupWaitTime: null,
            deliveryWaitTime: null,
            dGClass: data.DgClass,
            dGDocs: data.DgClass.HasValue,
            loggedInContactId: data.LoggedInContactId,
            accessorialChargeGroupId: data.AccessorialChargeGroupId,
            deliverByDateTime: data.DeliverByDateTime,
            pickupTimeZone: data.PickupTimeZone,
            deliverByTimeZone: data.DeliverByTimeZone,
            recurringName: data.RecurringName,
            recurringDays: data.RecurringDays,
            recurringFrequency: data.RecurringFrequency,
            recurringHoliday: null,
            recurringInitialDays: data.RecurringInitialDays,
            tenantCurrentTime: data.TenantCurrentTime,
            dimensionsType: null,
            cubicList: data.CubicList,
            weightList: data.WeightList,
            barcodeList: data.BarcodeList,
            forceTucJobPush: null,
            jobBookingID: null,
            pickupReadyDateTime: null,
            jobID: jobIdParam,
            message: messageParam,
            returnValue: returnValueParam,
            cancellationToken: cancellationToken);

        var success = returnValueParam.Value == 0 || jobIdParam.Value.HasValue;
        if (!success)
        {
            throw new InvalidOperationException($"Failed to create quick add job: {messageParam.Value}");
        }

        return jobIdParam.Value ?? throw new InvalidOperationException("Failed to get job id from quick add job");

        static string SafeDecimalToString(decimal? value) => value?.ToString();

        static int? SafeParseZipCode(string zipCode) =>
            int.TryParse(zipCode, out var result) ? result : null;
    }

    private const string IccTypeName = "Inter-courier charge";

    /// <summary>
    /// Builds the deduction (from courier) and extra payment (to courier) for an inter-courier
    /// charge. The dialog only submits a non-negative amount, so the magnitude is taken via
    /// <see cref="Math.Abs(decimal)"/>; direction comes from which table each row lives in.
    /// </summary>
    internal static (CourierDeduction deduction, CourierExtraPayment extraPayment) BuildIccAdjustments(
        InterCourierChargeViewModel viewModel,
        int deductionTypeId,
        int extraPaymentTypeId,
        DateTime currentTime)
    {
        var amount = Math.Abs(viewModel.Amount);
        var reference = (viewModel.Reference ?? string.Empty).Trim();
        if (reference.Length > 50)
        {
            reference = reference[..50];
        }

        var storedReference = reference.Length == 0 ? null : reference;

        var deduction = new CourierDeduction
        {
            Created = currentTime,
            CourierId = viewModel.FromCourierId,
            Reference = storedReference,
            Date = currentTime.Date,
            CourierDeductionLines =
            [
                new CourierDeductionLine
                {
                    Created = currentTime,
                    DeductionTypeId = deductionTypeId,
                    Description = $"Inter-courier charge to courier # {viewModel.ToCourierId}",
                    Quantity = 1,
                    UnitPrice = amount
                }
            ]
        };

        var extraPayment = new CourierExtraPayment
        {
            Created = currentTime,
            CourierId = viewModel.ToCourierId,
            Reference = storedReference,
            Date = currentTime.Date,
            CourierExtraPaymentLines =
            [
                new CourierExtraPaymentLine
                {
                    Created = currentTime,
                    ExtraPaymentTypeId = extraPaymentTypeId,
                    Description = $"Inter-courier charge from courier # {viewModel.FromCourierId}",
                    Quantity = 1,
                    UnitPrice = amount
                }
            ]
        };

        return (deduction, extraPayment);
    }

    /// <summary>
    /// Archive-table counterpart of <see cref="UpdatePackagesForJobAsync"/>. Mirrors the same
    /// delete-and-reinsert flow against tucJobItemsArchive / tucJobArchive for archived jobs.
    /// </summary>
    private async Task UpdatePackagesForArchivedJobAsync(int jobId,
        IReadOnlyList<ParcelDimensions> parcels,
        bool? calculateDimsOncePerJob = null)
    {
        var effectiveJobId = await Context.GetEffectiveArchiveJobIdAsync(jobId);
        var childJobId = await IsStopJob(jobId) ? jobId : (int?)null;

        Log.Information(
            "UpdatePackages for archived Job {JobId} (effective {EffectiveJobId}, child {ChildJobId}): {Count} parcels",
            jobId, effectiveJobId, childJobId, parcels.Count);

        var strategy = Context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();

            var before = await Context.TucJobItemsArchives
                .Where(i => i.JobId == effectiveJobId && i.ChildJobId == childJobId)
                .Select(i => new PackageChangeNote.Line(i.Notes, i.Length, i.Depth, i.Height, i.Weight, i.Items))
                .ToListAsync();
            var changeNote = PackageChangeNoteText(before, parcels);

            await Context.TucJobItemsArchives
                .Where(i => i.JobId == effectiveJobId &&
                            (childJobId == null || i.ChildJobId == childJobId))
                .ExecuteDeleteAsync();

            if (parcels.Count > 0)
            {
                var maxItemId = await Context.TucJobItemsArchives
                    .Where(i => i.JobId == effectiveJobId)
                    .MaxAsync(i => (int?)i.ItemId) ?? 0;

                var nextItemId = maxItemId + 1;

                var newItems = parcels.Select(p => new TucJobItemsArchive
                {
                    JobId = effectiveJobId,
                    ChildJobId = childJobId,
                    Height = p.Height ?? 0,
                    Length = p.Length ?? 0,
                    Depth = p.Depth ?? 0,
                    Weight = p.Weight ?? 0,
                    Cubic = p.Cubic,
                    Notes = p.ItemName,
                    Barcode = p.Barcode,
                    Items = 1,
                    ItemId = nextItemId++
                }).ToList();

                await Context.TucJobItemsArchives.AddRangeAsync(newItems);
            }

            if (changeNote != null)
                await SaveNoteToMultipleArchivedJobsAsync([jobId], changeNote);
            await Context.SaveChangesAsync();

            var parentLines = Context.TucJobItemsArchives
                .Where(i => i.JobId == effectiveJobId && i.ChildJobId == null)
                .Select(i => new ItemLine { Items = i.Items, Weight = i.Weight });

            if (childJobId == null)
            {
                var (qty, weight) = await SumItemLinesAsync(parentLines);
                await Context.TucJobArchives
                    .Where(j => (j.UcjbId == effectiveJobId || j.RootParentId == effectiveJobId) &&
                                !Context.TucJobItemsArchives.Any(i => i.ChildJobId == j.UcjbId))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.UcjbQty, qty)
                        .SetProperty(j => j.UcjbWeight, weight));
            }
            else
            {
                var ownLines = Context.TucJobItemsArchives
                    .Where(i => i.JobId == effectiveJobId && i.ChildJobId == childJobId)
                    .Select(i => new ItemLine { Items = i.Items, Weight = i.Weight });
                var (qty, weight) = await SumItemLinesAsync(
                    await ownLines.AnyAsync() ? ownLines : parentLines);
                await Context.TucJobArchives
                    .Where(j => j.UcjbId == jobId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.UcjbQty, qty)
                        .SetProperty(j => j.UcjbWeight, weight));
            }

            if (calculateDimsOncePerJob.HasValue)
            {
                int? dimensionsType = calculateDimsOncePerJob.Value ? 2 : null;
                var dimsJobs = childJobId == null
                    ? Context.TucJobArchives.Where(j => j.UcjbId == effectiveJobId || j.RootParentId == effectiveJobId)
                    : Context.TucJobArchives.Where(j => j.UcjbId == jobId);
                await dimsJobs.ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.DimensionsType, dimensionsType));
            }

            await transaction.CommitAsync();
        });
    }

    private async Task UpdateArchivedJobWeightAsync(int jobId, decimal weight)
    {
        if (await IsStopJob(jobId))
        {
            await Context.TucJobArchives
                .Where(j => j.UcjbId == jobId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UcjbWeight, (double)weight));
            return;
        }

        var effectiveJobId = await Context.GetEffectiveArchiveJobIdAsync(jobId);
        await Context.TucJobArchives
            .Where(j => j.UcjbId == effectiveJobId || j.RootParentId == effectiveJobId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.UcjbWeight, (double)weight));
    }

    /// <summary>
    /// Checks if a job can be split.
    /// A job can be split if it has no flights assigned .
    /// Child jobs can now be split.
    /// </summary>
    /// <param name="jobId">The job ID to check.</param>
    /// <returns>True if the job can be split, false otherwise.</returns>
    public async Task<bool> CanJobBeSplitAsync(int jobId)
    {
        var result = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => new { HasFlights = j.TucJobNationwides.Any() })
            .FirstOrDefaultAsync();

        return result is { HasFlights: false };
    }

    /// <summary>
    /// Gets all child job IDs for a split parent job.
    /// </summary>
    /// <param name="parentJobId">The parent job ID.</param>
    /// <returns>List of child job IDs.</returns>
    public async Task<IReadOnlyList<int>> GetSplitJobChildrenAsync(int parentJobId) =>
        await Context.TucJobs
            .Where(j => j.ParentId == parentJobId)
            .Select(j => j.UcjbId)
            .ToListAsync();

    internal static PerformanceSpendReportModel MapToPerformanceSpendReportModel(ClientJobsReportRow row)
    {
        var totalTime = row.Booked != null && row.Delivered != null
            ? (int?)Math.Round((row.Delivered.Value.TimeOfDay - row.Booked.Value.TimeOfDay).TotalMinutes,
                MidpointRounding.AwayFromZero)
            : null;

        return new PerformanceSpendReportModel
        {
            JobNumber = row.JobNumber,
            UcjbType = row.JobType switch { 1 => "Pick up from us", 2 => "Deliver to us", 3 => "3rd party", _ => null },
            Date = row.Date?.ToString("dd-MMM-yy"),
            Booked = row.Booked?.ToString("HH:mm"),
            BookedBy = row.BookedBy,
            PickedUpTime = row.PickedUpTime?.ToString("yyyy-MM-dd HH:mm:ss"),
            Delivered = row.Delivered?.ToString("yyyy-MM-dd HH:mm:ss"),
            TotalTime = totalTime?.ToString(),
            DeliveryMins = totalTime != null && row.Minutes != null ? (totalTime - row.Minutes)?.ToString() : null,
            PodName = row.PodName,
            Booker = row.BookedBy,
            AchievedSpeed = row.AcceptedSpeed,
            From = row.FromSuburb,
            FromPostcode = row.FromPostcode,
            To = string.IsNullOrEmpty(row.ToSuburb) || row.ToSuburb == "Unknown"
                ? row.ToSuburbFromAddress ?? "Unknown"
                : row.ToSuburb,
            ToPostcode = row.ToPostcode,
            UcjbFromAddr = row.FromAddr,
            Address = row.ToAddr,
            Courier = row.CourierId?.ToString(),
            LatePickup = row.LatePickup?.ToString(),
            LateDelivery = row.LateDelivery?.ToString(),
            UcclLegalName = row.ClientLegalName,
            UcjbSpeed = row.Speed,
            Notes = row.Notes,
            ChargeExclGst = row.Amount?.ToString("F2"),
            RefA = row.RefA,
            RefB = row.RefB,
            UrgentRef = row.OurRef,
            Weight = row.Weight?.ToString(),
            Vehicle = row.Size switch { 1 or 2 => "Car", 3 => "Van", 4 => "Truck", _ => null },
            Quantity = row.Quantity?.ToString(),
            UcjbYear = row.Year?.ToString(),
            UcjbMonth = row.Month?.ToString(),
            Code = row.CourierCode,
            UccrName = row.CourierName,
            UcjbInvoiceNo = row.InvoiceNo?.ToString(),
            UcjbLocked = row.Locked?.ToString(),
            UcjbClientId = row.ClientId?.ToString(),
            UcclNote = row.ClientNote,
            Minutes = row.Minutes?.ToString(),
            FuelSurchargeAmount = row.FuelSurchargeAmount,
            RawBaseAmount = row.RawBaseAmount
        };
    }

    /// <summary>
    /// Resolves the suburb for an edited address on non-US tenants, mirroring the suburb match
    /// DD_stpJob_Excelerator_Insert performs at job creation. Returns null when nothing matches so
    /// the existing suburb survives rather than being downgraded to Unknown.
    /// </summary>
    private async Task<int?> ResolveSuburbIdAsync(AddressViewModel address)
    {
        if (_infoService.IsUsTenant())
        {
            return null;
        }

        return await suburbResolver.ResolveAsync(address.AddressLine5, address.AddressLine7);
    }

    private async Task RepriceRegularOrArchivedWithReasonAsync(RepriceJobWithBaseAmountModel data, decimal totalAmount)
    {
        var rowsChanged = await RepriceRegularOrArchivedJobAsync(new SimpleRepriceJobModel
        {
            JobId = data.JobId, NewPrice = totalAmount, Reason = data.Reason
        });

        if (rowsChanged == 0)
        {
            throw new InvalidOperationException($"Job {data.JobId} not found");
        }
    }

    private async Task<int> RepriceRegularOrArchivedJobAsync(SimpleRepriceJobModel data)
    {
        var strategy = Context.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await Context.Database.BeginTransactionAsync();

            var live = await Context.TucJobs
                .Where(j => j.UcjbId == data.JobId)
                .Select(j => new { j.UcjbAmount })
                .FirstOrDefaultAsync();
            var archived = live is null
                ? await Context.TucJobArchives
                    .Where(j => j.UcjbId == data.JobId)
                    .Select(j => new { j.UcjbAmount })
                    .FirstOrDefaultAsync()
                : null;

            var current = live ?? archived;
            if (current is null)
            {
                return 0;
            }

            var rowsChanged = live is not null
                ? await Context.TucJobs
                    .Where(j => j.UcjbId == data.JobId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(j => j.RatedManually, true)
                        .SetProperty(j => j.UcjbAmount, data.NewPrice))
                : await Context.TucJobArchives
                    .Where(j => j.UcjbId == data.JobId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(j => j.RatedManually, true)
                        .SetProperty(j => j.UcjbAmount, data.NewPrice));

            StagePricingJourneyRow(data.JobId, live is null, "PricingChangeReason",
                FormatAmountJourneyValue(current.UcjbAmount), FormatAmountJourneyValue(data.NewPrice), data.Reason);

            await Context.SaveChangesAsync();
            await transaction.CommitAsync();
            return rowsChanged;
        });
    }

    private async Task UpdateJobCouriersAsync(IReadOnlyList<JobManualPriceModel> data,
        Dictionary<int, TucJob> dbDataDict,
        Dictionary<int, TucJobArchive> dbDataArchiveDict)
    {
        var courierCodes = data.Where(d => !string.IsNullOrWhiteSpace(d.CourierCode))
            .Select(d => d.CourierCode.Trim())
            .Distinct()
            .ToList();

        if (courierCodes.Count == 0)
        {
            Log.Information("No courier updates requested");
            return;
        }

        var courierLookup = await Context.TucCouriers
            .Where(c => courierCodes.Contains(c.Code) && c.Active)
            .ToDictionaryAsync(c => c.Code, c => c.UccrId);

        foreach (var d in data.Where(d => !string.IsNullOrWhiteSpace(d.CourierCode)))
        {
            dynamic match = dbDataDict.TryGetValue(d.Id, out var activeJob) ? activeJob
                : dbDataArchiveDict.TryGetValue(d.Id, out var archivedJob) ? archivedJob
                : null;

            if (match == null)
            {
                Log.Warning("Job with ID {DId} not found for courier update", d.Id);
                continue;
            }

            var trimmedCode = d.CourierCode.Trim();
            if (courierLookup.TryGetValue(trimmedCode, out var courierId))
            {
                bool isArchived = match is TucJobArchive;
                var refusal = await AllocationRules.RefusalAsync(Context, [d.Id], courierId, isArchived);
                if (refusal is not null)
                {
                    Log.Warning("Courier {CourierCode} not set on job {DId}: {Refusal}", trimmedCode, d.Id, refusal);
                    continue;
                }

                // An upload that also prices the job releases it in the same save.
                if (!isArchived && d.Amount is not > 0)
                {
                    await InternationalHoldRules.EnsureReleasableAsync(Context, [d.Id]);
                }

                match.UcjbCourierId = courierId;
                Log.Information("Job {DId} courier updated to {CourierCode} (ID: {CourierId})",
                    d.Id, trimmedCode, courierId);
            }
            else
            {
                Log.Warning("Courier code '{CourierCode}' not found in database for job {DId}",
                    trimmedCode, d.Id);
            }
        }
    }

    private async Task UpdateJobStatusesAsync(IReadOnlyList<JobManualPriceModel> data,
        Dictionary<int, TucJob> dbDataDict,
        Dictionary<int, TucJobArchive> dbDataArchiveDict)
    {
        var statusNames = data.Where(d => !string.IsNullOrWhiteSpace(d.StatusName))
            .Select(d => d.StatusName)
            .Distinct()
            .ToList();

        if (statusNames.Count == 0)
        {
            Log.Information("No status updates requested");
            return;
        }

        var statusLookup = await Context.TucJobStatuses
            .Where(s => statusNames.Contains(s.UcjsName))
            .ToDictionaryAsync(s => s.UcjsName, s => s.UcjsId);

        foreach (var d in data.Where(d => !string.IsNullOrWhiteSpace(d.StatusName)))
        {
            dynamic match = dbDataDict.TryGetValue(d.Id, out var activeJob) ? activeJob
                : dbDataArchiveDict.TryGetValue(d.Id, out var archivedJob) ? archivedJob
                : null;

            if (match == null)
            {
                Log.Warning("Job with ID {DId} not found for status update", d.Id);
                continue;
            }

            if (match.UcjbVoid)
            {
                Log.Warning("Skipping status update for voided job {DId}", d.Id);
                continue;
            }

            if (statusLookup.TryGetValue(d.StatusName, out var statusId))
            {
                match.UcjbStatus = statusId;

                // Status Void without the flag leaves the job invoiceable (invoice process keys on UcjbVoid).
                if (statusId == (int)JobStatus.Void)
                {
                    match.UcjbVoid = true;
                }

                Log.Information("Job {DId} status updated to {StatusName} (ID: {StatusId})",
                    d.Id, d.StatusName, statusId);
            }
            else
            {
                Log.Warning("Status name '{StatusName}' not found in database for job {DId}",
                    d.StatusName, d.Id);
            }
        }
    }

    private async Task UpdateParentJobCompletionDetailsAsync(
        int parentId,
        int jobStatus,
        string podName,
        DateTime completionTime,
        bool isArchived)
    {
        if (isArchived)
        {
            var parentJob = await Context.TucJobArchives
                .AsTracking()
                .FirstOrDefaultAsync(j => j.UcjbId == parentId &&
                                          j.UcjbSpeed != 79);

            if (parentJob != null)
            {
                parentJob.UcjbJobDone = true;
                parentJob.UcjbPodname = podName;
                parentJob.UcjbComplTime = completionTime;

                if (!parentJob.UcjbVoid)
                {
                    parentJob.UcjbStatus = jobStatus;
                }
            }
        }
        else
        {
            var parentJob = await Context.TucJobs
                .AsTracking()
                .FirstOrDefaultAsync(j => j.UcjbId == parentId &&
                                          j.UcjbSpeed != 79);

            if (parentJob != null)
            {
                parentJob.UcjbJobDone = true;
                parentJob.UcjbPodname = podName;
                parentJob.UcjbComplTime = completionTime;

                if (!parentJob.UcjbVoid)
                {
                    parentJob.UcjbStatus = jobStatus;
                }
            }
        }
    }

    /// <summary>
    /// Parses a POD time string into a wall-clock DateTime in the delivery timezone.
    /// Handles DateTimeOffset strings (with timezone offset), time-only inputs, and plain DateTime strings.
    /// Falls back to current time in the delivery timezone if podTime is empty or parsing fails.
    /// </summary>
    /// <param name="podTime">The POD time string from the frontend.</param>
    /// <param name="deliveryTimeZone">The delivery location's timezone (used for fallback to "now").</param>
    private DateTime ParsePodTime(string podTime, TimeZone deliveryTimeZone)
    {
        var deliveryNow = _infoService.GetCurrentTimeFromTimeZone(deliveryTimeZone);

        if (string.IsNullOrWhiteSpace(podTime))
        {
            return deliveryNow;
        }

        if (DateTimeOffset.TryParse(podTime, out var parsedOffset))
        {
            return parsedOffset.DateTime;
        }

        if (!DateTime.TryParse(podTime, out var parsedTime))
        {
            return deliveryNow;
        }

        if (parsedTime.Date == DateTime.MinValue.Date || parsedTime.Year == 1)
        {
            return deliveryNow.Date.Add(parsedTime.TimeOfDay);
        }

        return parsedTime;
    }

    /// <summary>
    /// Gets the job ID along with all its children IDs (if any).
    /// </summary>
    private async Task<IReadOnlyList<int>> GetJobWithChildrenAsync(int jobId)
    {
        var childIds = await Context.TucJobs
            .Where(LiveJobFamily.ChildOf(Context, jobId))
            .Select(j => j.UcjbId)
            .TagWith("GetJobWithChildren - Get children")
            .ToListAsync();

        childIds.Add(jobId);
        return childIds;
    }

    private async Task<IReadOnlyList<int>> GetAllRelatedJobIdsIncludingParentAsync(int jobId)
    {
        if (!await Context.TucJobs.AnyAsync(j => j.UcjbId == jobId))
        {
            return [];
        }

        var rootId = await Context.GetJobParentIdAsync(jobId) ?? jobId;
        var relatedJobIds = await Context.TucJobs
            .Where(LiveJobFamily.ChildOf(Context, rootId))
            .Select(j => j.UcjbId)
            .ToListAsync();

        relatedJobIds.Add(rootId);
        relatedJobIds.Add(jobId);
        return relatedJobIds.Distinct().ToList();
    }

    /// <summary>
    /// The dialog's selection is client data: re-derive the target job's family and refuse the void if
    /// any selected id is outside it, so a stale or wrong list can never void another booking's jobs.
    /// </summary>
    private async Task EnsureSelectionBelongsToFamilyAsync(VoidJobRequest data)
    {
        var family = await GetRelatedJobsMultiSelectListAsync(data.JobId, false);
        EnsureSubsetOf(data.SelectedJobIds ?? [], family.Where(f => !f.IsBulkJob).Select(f => f.Id));
        EnsureSubsetOf(data.SelectedBulkJobIds ?? [], family.Where(f => f.IsBulkJob).Select(f => f.Id));
    }

    private static void EnsureSubsetOf(IEnumerable<int> selected, IEnumerable<int> allowed)
    {
        var outside = selected.Except(allowed).ToList();
        if (outside.Count > 0)
        {
            Log.Warning("Void refused: selected ids {OutsideIds} are not in the target job's family", outside);
            throw new VoidSelectionException(
                "Some of the selected jobs aren't part of this booking. Refresh and try again.");
        }
    }

    private async Task<IReadOnlyList<int>> GetAllRelatedBulkJobIdsIncludingParentAsync(int bulkJobId)
    {
        var familyRootId = await Context.TblBulkJobs
            .Where(j => j.BulkJobId == bulkJobId)
            .Select(BulkJobFamily.RootIdOf)
            .FirstOrDefaultAsync();

        if (familyRootId == 0)
        {
            return [];
        }

        return await Context.TblBulkJobs
            .Where(BulkJobFamily.MemberOf(familyRootId))
            .Select(j => j.BulkJobId)
            .ToListAsync();
    }

    /// <summary>
    /// Gets the bulk job ID along with all its children IDs (if any).
    /// </summary>
    private async Task<IReadOnlyList<int>> GetBulkJobWithChildrenAsync(int bulkJobId)
    {
        var childIds = await Context.TblBulkJobs
            .Where(j => j.BulkParentId == bulkJobId || j.ParentId == bulkJobId)
            .Select(j => j.BulkJobId)
            .ToListAsync();

        childIds.Add(bulkJobId);
        return childIds;
    }

    /// <summary>
    /// Gets the archived job ID along with all its children IDs (if any).
    /// </summary>
    private async Task<IReadOnlyList<int>> GetArchivedJobWithChildrenAsync(int jobId)
    {
        var childIds = await Context.TucJobArchives
            .Where(LiveJobFamily.ArchivedChildOf(Context, jobId))
            .Select(j => j.UcjbId)
            .TagWith("GetArchivedJobWithChildren - Get children")
            .ToListAsync();

        childIds.Add(jobId);
        return childIds;
    }

    /// <summary>
    /// Gets all related archived job IDs including parent and siblings.
    /// </summary>
    private async Task<IReadOnlyList<int>> GetAllRelatedArchivedJobIdsIncludingParentAsync(int jobId)
    {
        if (!await Context.TucJobArchives.AnyAsync(j => j.UcjbId == jobId))
        {
            return [];
        }

        var rootId = await Context.GetEffectiveArchiveJobIdAsync(jobId);
        var relatedJobIds = await Context.TucJobArchives
            .Where(LiveJobFamily.ArchivedChildOf(Context, rootId))
            .Select(j => j.UcjbId)
            .ToListAsync();

        relatedJobIds.Add(rootId);
        relatedJobIds.Add(jobId);
        return relatedJobIds.Distinct().ToList();
    }

    private async Task SetJobAsManuallyPriceAsync(int jobId,
        string note)
    {
        await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.RatedManually, true));

        await SaveNoteAsync(jobId, note, noteType: NoteType.PricingUpdate);
    }

    /// <summary>
    /// True when <paramref name="jobId"/> is a split child (docs/pricing/job-splitting-price-
    /// breakdown.md §6) — its price is derived from its parent and must never be edited directly,
    /// live or archived. Checked server-side so no caller (bulk import, partner sync, a stale UI)
    /// can bypass the invariant the way a UI-only gate could.
    /// </summary>
    private async Task<bool> IsSplitChildAsync(int jobId, bool isArchived) =>
        (isArchived
            ? await Context.TucJobArchives.Where(j => j.UcjbId == jobId)
                .Select(j => j.JobRelationshipTypeId).FirstOrDefaultAsync()
            : await Context.TucJobs.Where(j => j.UcjbId == jobId)
                .Select(j => j.JobRelationshipTypeId).FirstOrDefaultAsync())
        == (int)JobRelationshipTypes.SplitChild;

    /// <summary>
    /// True when <paramref name="jobId"/> is a split parent, live or archived. Unlike
    /// <see cref="IsLiveSplitParentAsync"/>, this doesn't bail out for an archived job.
    /// </summary>
    private async Task<bool> IsSplitParentAsync(int jobId, bool isArchived) =>
        (isArchived
            ? await Context.TucJobArchives.Where(j => j.UcjbId == jobId)
                .Select(j => j.JobRelationshipTypeId).FirstOrDefaultAsync()
            : await Context.TucJobs.Where(j => j.UcjbId == jobId)
                .Select(j => j.JobRelationshipTypeId).FirstOrDefaultAsync())
        == (int)JobRelationshipTypes.SplitParent;

    /// <summary>
    /// True when <paramref name="jobId"/> is a split parent whose PricingBreakdownAllocation rows
    /// (if any) need rewriting after this edit — false for a job split before that table existed
    /// (§5: no backfill, no allocation rows to rewrite) or for any non-split job.
    /// </summary>
    /// <remarks>
    /// Archived split parents are out of scope for now: PricingBreakdownAllocationService only
    /// operates on the live tables, so an archived split parent's item edit still falls back to
    /// <see cref="RecalculateJobAmountFromBreakdownAsync"/>'s plain sum, exactly as before this
    /// feature — a known, called-out gap, not a silent regression.
    /// </remarks>
    private async Task<bool> IsLiveSplitParentAsync(int? jobId, bool isArchived)
    {
        if (isArchived || !jobId.HasValue)
        {
            return false;
        }

        var relType = await Context.TucJobs.Where(j => j.UcjbId == jobId)
            .Select(j => j.JobRelationshipTypeId).FirstOrDefaultAsync();
        if (relType != (int)JobRelationshipTypes.SplitParent)
        {
            return false;
        }

        // A pre-feature split has every item's ChildJobId pointing at a leg — no root (unattributed)
        // item for RewriteAllocationsForParentAsync to rewrite. Without this check every split
        // parent looked "live", so a legacy split's item edit silently no-opped there instead of
        // falling through to RecalculateJobAmountFromBreakdownAsync's plain per-leg sum.
        return await Context.PricingBreakdowns.AnyAsync(p => p.JobId == jobId && p.ChildJobId == null);
    }

    /// <summary>
    /// Keeps a split parent's own UcjbAmount equal to its items' total revenue — the one revenue
    /// figure the grid shows, whichever job it was opened from.
    /// </summary>
    private async Task SetSplitParentAmountFromItemsAsync(int parentJobId, bool isArchived)
    {
        if (isArchived)
        {
            var archiveSum = await Context.PricingBreakdownArchives
                .Where(p => p.JobId == parentJobId && p.ChildJobId == null)
                .SumAsync(p => (decimal?)p.ChargeAmount) ?? 0m;
            await Context.TucJobArchives
                .Where(j => j.UcjbId == parentJobId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.UcjbAmount, archiveSum));
            return;
        }

        var sum = await Context.PricingBreakdowns
            .Where(p => p.JobId == parentJobId && p.ChildJobId == null)
            .SumAsync(p => (decimal?)p.ChargeAmount) ?? 0m;
        await Context.TucJobs
            .Where(j => j.UcjbId == parentJobId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(j => j.UcjbAmount, sum));
    }

    /// <summary>
    /// True when <paramref name="parentJobId"/> is an archived split parent with its own root
    /// (unattributed) item — the archived mirror of <see cref="IsLiveSplitParentAsync"/>'s
    /// structural check. Per-leg allocation rows don't have to exist yet;
    /// them either way, so Add/Delete on a fully-legacy archived split (no allocation rows yet,
    /// but with its own item) still goes through the split-aware rewrite instead of falling back
    /// to a flat sum.
    /// </summary>
    private async Task<bool> IsEditableArchivedSplitParentAsync(int parentJobId)
    {
        if (!await IsSplitParentAsync(parentJobId, isArchived: true))
        {
            return false;
        }

        return await Context.PricingBreakdownArchives
            .AnyAsync(p => p.JobId == parentJobId && p.ChildJobId == null);
    }

    private async Task ThrowIfSplitRevenueLockedAsync(int parentJobId)
    {
        var lockState = await GetSplitPricingLockStateAsync(parentJobId);
        if (lockState.RevenueLocked)
        {
            throw new InvalidOperationException(
                $"Job {parentJobId}'s revenue is locked: {lockState.RevenueLockReason}.");
        }
    }

    private async Task RewriteArchivedSplitParentAsync(int parentJobId)
    {
        var legIds = await GetArchivedSplitCurrentLegIdsAsync(parentJobId);
        var fallbackShareByLeg = await GetArchivedLegAmountSharesAsync(legIds);
        await PricingBreakdownAllocation.RewriteArchivedAllocationsForParentAsync(
            Context, parentJobId, legIds, fallbackShareByLeg);
        await SetSplitParentAmountFromItemsAsync(parentJobId, isArchived: true);
    }

    /// <summary>
    /// Each leg's revenue share, proportional to its own persisted TucJobArchive.UcjbAmount — the
    /// fallback used when a leg has no PricingBreakdownAllocationArchive rows for any item yet, so
    /// a real historical split (e.g. mileage-based) isn't flattened to an equal split just because
    /// per-leg pricing wasn't recorded at the time. Falls back to an equal split only when every
    /// current leg's amount is zero or unset.
    /// </summary>
    private async Task<Dictionary<int, decimal>> GetArchivedLegAmountSharesAsync(List<int> legIds)
    {
        if (legIds.Count == 0)
        {
            return [];
        }

        var amountByLeg = await Context.TucJobArchives
            .Where(j => legIds.Contains(j.UcjbId))
            .ToDictionaryAsync(j => j.UcjbId, j => j.UcjbAmount ?? 0m);

        var total = legIds.Sum(amountByLeg.GetValueOrDefault);
        if (total <= 0m)
        {
            var equalShare = 100m / legIds.Count;
            return legIds.ToDictionary(id => id, _ => equalShare);
        }

        return legIds.ToDictionary(id => id, id => amountByLeg.GetValueOrDefault(id) / total * 100m);
    }

    /// <summary>Non-void legs of a split parent, whichever of TucJobArchives / TucJobs holds each.</summary>
    private Task<List<int>> GetArchivedSplitCurrentLegIdsAsync(int parentJobId) =>
        Context.TucJobArchives
            .Where(j => j.ParentId == parentJobId && j.UcjbId != parentJobId && !j.UcjbVoid)
            .Select(j => j.UcjbId)
            .Union(Context.TucJobs
                .Where(j => j.ParentId == parentJobId && j.UcjbId != parentJobId && !j.UcjbVoid)
                .Select(j => j.UcjbId))
            .ToListAsync();

    private async Task<List<int>> GetArchivedSplitLegIdsOrThrowAsync(int parentJobId)
    {
        if (!await IsSplitParentAsync(parentJobId, isArchived: true))
        {
            throw new InvalidOperationException($"Job {parentJobId} is not an archived split parent.");
        }

        var legIds = await GetArchivedSplitCurrentLegIdsAsync(parentJobId);
        if (legIds.Count == 0)
        {
            throw new InvalidOperationException(
                $"Job {parentJobId} has no current legs to allocate pricing across.");
        }

        return legIds;
    }

    /// <summary>
    /// Recalculates a job's total amount from the sum of its current breakdown lines and
    /// writes the result back to TucJob.UcjbAmount / TucJobArchive.UcjbAmount /
    /// TucJobBooking.UcbkAmount. Keeps the job's displayed price in lock-step with the
    /// breakdown dialog's "Total Revenue" after every breakdown CRUD.
    /// </summary>
    private async Task RecalculateJobAmountFromBreakdownAsync(
        int? jobId,
        int? prebookJobId,
        int? childJobId,
        bool isArchived)
    {
        if (prebookJobId.HasValue)
        {
            var prebookSum = await Context.PricingBreakdowns
                .Where(p => p.PrebookJobId == prebookJobId)
                .SumAsync(p => (decimal?)p.ChargeAmount) ?? 0m;

            await Context.TucJobBookings
                .Where(j => j.UcbkId == prebookJobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.UcbkAmount, prebookSum));
            return;
        }

        if (!jobId.HasValue)
        {
            return;
        }

        if (isArchived)
        {
            var archiveSum = await Context.PricingBreakdownArchives
                .Where(p => p.JobId == jobId)
                .SumAsync(p => (decimal?)p.ChargeAmount) ?? 0m;

            await Context.TucJobArchives
                .Where(j => j.UcjbId == jobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.UcjbAmount, archiveSum));
            return;
        }

        var parentSum = await Context.PricingBreakdowns
            .Where(p => p.JobId == jobId)
            .SumAsync(p => (decimal?)p.ChargeAmount) ?? 0m;

        await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.UcjbAmount, parentSum));

        if (childJobId.HasValue && childJobId.Value != jobId.Value)
        {
            var childSum = await Context.PricingBreakdowns
                .Where(p => p.JobId == jobId && p.ChildJobId == childJobId)
                .SumAsync(p => (decimal?)p.ChargeAmount) ?? 0m;

            await Context.TucJobs
                .Where(j => j.UcjbId == childJobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.UcjbAmount, childSum));
        }
    }

    /// <summary>
    /// When a child job's amount is manually set, scales the parent's pricing breakdown lines
    /// for that child proportionally to sum to the new amount.
    /// No-ops if no breakdown lines reference this job as a child.
    /// </summary>
    private async Task SyncBreakdownLinesToChildAmountAsync(int childJobId, decimal newAmount)
    {
        var parentId = await Context.TucJobs
            .Where(j => j.UcjbId == childJobId)
            .Select(j => j.ParentId)
            .FirstOrDefaultAsync();

        if (parentId == null)
        {
            return;
        }

        var effectiveParentId = await Context.GetEffectiveJobIdAsync(parentId.Value);

        var lines = await Context.PricingBreakdowns
            .Where(pb => pb.ChildJobId == childJobId && pb.JobId == effectiveParentId)
            .ToListAsync();

        if (lines.Count == 0)
        {
            return;
        }

        var currentTotal = lines.Sum(l => l.ChargeAmount);

        if (currentTotal == 0 || newAmount == 0)
        {
            foreach (var line in lines)
            {
                line.ChargeAmount = 0;
            }
        }
        else
        {
            var scaleFactor = newAmount / currentTotal;
            var allocated = 0m;

            for (var i = 0; i < lines.Count - 1; i++)
            {
                var scaled = Math.Round(lines[i].ChargeAmount * scaleFactor, 2, MidpointRounding.AwayFromZero);
                lines[i].ChargeAmount = scaled;
                allocated += scaled;
            }

            lines[^1].ChargeAmount = newAmount - allocated;
        }

        await Context.SaveChangesAsync();

        await SetJobAsManuallyPriceAsync(effectiveParentId,
            string.Create(_infoService.GetCulture(), $"Breakdown updated: child job {childJobId} manually repriced to {newAmount:C}"));
    }

    private async Task SetPrebookJobAsManuallyPriceAsync(int prebookJobId,
        string note)
    {
        await Context.TucJobBookings
            .Where(j => j.UcbkId == prebookJobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.RatedManually, true));

        await CreateNewRecurringJobNote(prebookJobId, note, false, NoteType.PricingUpdate);
    }

    private async Task SetArchiveJobAsManuallyPriceAsync(int jobId, string note)
    {
        await Context.TucJobArchives
            .Where(j => j.UcjbId == jobId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.RatedManually, true));

        await SaveNoteToMultipleArchivedJobsAsync([jobId], note, noteType: NoteType.PricingUpdate);

        var staffId = _infoService.GetStaffIdOrNull();
        Context.JobDeliveryJourneyArchives.Add(new JobDeliveryJourneyArchive
        {
            JobId = jobId,
            ChangeType = nameof(DeliveryJourneyChangeType.JobUpdate),
            FieldName = "PriceBreakdown",
            Comments = note,
            StaffId = staffId,
            UpdatedAt = DateTime.UtcNow,
            UpdatedByType = DeliveryJourneyUpdatedBy.TypeForStaffId(staffId)
        });
        await Context.SaveChangesAsync();
    }

    public async Task<string> GenerateJobNumberAsync(int jobTypeId)
    {
        var staffInfo = await _infoService.GetStaffInfoAsync()
                        ?? throw new InvalidOperationException("Unable to resolve staff info to number a job.");
        return await GenerateJobNumberAsync(staffInfo.Id, jobTypeId);
    }

    private async Task<string> GenerateJobNumberAsync(
        int staffId,
        int jobTypeId,
        DespatchContext customContext = null,
        CancellationToken cancellationToken = default
    )
    {
        var context = customContext ?? Context;
        var jobNumberOutput = new OutputParameter<string>();
        var returnValue = new OutputParameter<int>();

        await context.Procedures.NET_stpJob_Insert_JobNumberAsync(
            staffId,
            jobTypeId,
            jobNumberOutput,
            returnValue,
            cancellationToken
        );

        return jobNumberOutput.Value;
    }

    private async Task CloseTasksByJobIdsAsync(IReadOnlyList<int> jobIds) =>
        await Context.TucEvents
            .Where(t => jobIds.Contains(t.UcevJobId.Value) && !t.UcevClosed)
            .ExecuteUpdateAsync(setters => setters.SetProperty(e => e.UcevClosed, true));

    private async Task CloseAllBulkJobTasksAsync(IReadOnlyList<int> bulkJobIds)
    {
        var now = _clock.TenantNow;
        var staffId = _infoService.GetStaffId();

        await Context.TblBulkEvents
            .Where(t => bulkJobIds.Contains(t.BulkJobId.Value) && !t.ClosedDate.HasValue)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(e => e.ClosedDate, now)
                .SetProperty(e => e.ClosedByName,
                    Context.TucStaffs
                        .Where(s => s.UcstId == staffId)
                        .Select(s => s.UcstFirstName + " " + s.UcstLastName)
                        .FirstOrDefault()));
    }

    private async Task<bool> IsStopJob(int jobId)
    {
        var jobNumber = await Context.TucJobs
                            .Where(j => j.UcjbId == jobId)
                            .Select(j => j.UcjbNumber)
                            .FirstOrDefaultAsync()
                        ?? await Context.TucJobArchives
                            .Where(j => j.UcjbId == jobId)
                            .Select(j => j.UcjbNumber)
                            .FirstOrDefaultAsync();

        ArgumentNullException.ThrowIfNull(jobNumber);
        if (jobNumber.Length < 2)
        {
            return false;
        }

        var last = jobNumber[^1];
        var secondLast = jobNumber[^2];
        return char.IsLower(last) && last != 'v' && !char.IsLower(secondLast);
    }


    internal async Task MarkJobAsReadAsync(int jobId)
    {
        try
        {
            var staffId = _infoService.GetStaffIdOrNull();
            var currentTenantTime = _clock.TenantNow;

            await using var markReadContext = await _contextFactory.CreateDbContextAsync();

            // One round trip: null when there is no live job, true when it is already tracked.
            var alreadyTracked = await markReadContext.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(j => (bool?)(j.TucJobReadTracker != null))
                .TagWith("MarkJobAsRead - State")
                .FirstOrDefaultAsync();
            if (alreadyTracked != false)
            {
                return;
            }

            markReadContext.TucJobReadTrackers.Add(new TucJobReadTracker
            {
                JobId = jobId,
                HasBeenRead = true,
                ReadByStaffId = staffId,
                ReadTimestamp = currentTenantTime
            });

            await markReadContext.SaveChangesAsync();
        }
        catch (Exception e)
        {
            Log.Warning(e, "Failed to mark job {JobId} as read", jobId);
        }
    }

    private async Task<JobGroupViewModel> GetLiveJobByIdAsync(int jobId, CancellationToken cancellationToken)
    {
        var mainJobInfo = await Context.TucJobs
            .Where(j => j.UcjbId == jobId)
            .Select(j => new { j.UcjbId, FamilyRootId = j.ParentId ?? j.UcjbId })
            .TagWith("GetLiveJob - Family Root Lookup")
            .FirstOrDefaultAsync(cancellationToken);

        if (mainJobInfo == null)
        {
            return null;
        }

        var familyRootId = mainJobInfo.FamilyRootId;
        var returnLinkIds = await ReturnLinks.JobIdsAsync(Context, jobId, [familyRootId, jobId], cancellationToken);

        var allJobsInFamily = await Context.TucJobs
            .Where(j => j.UcjbId == familyRootId || j.ParentId == familyRootId || returnLinkIds.Contains(j.UcjbId))
            .Select(JobMappings.JobMappingCore())
            .TagWith("GetLiveJob - Complete Family")
            .ToListAsync(cancellationToken);

        var mainJob = allJobsInFamily.FirstOrDefault(j => j.Id == jobId);
        ArgumentNullException.ThrowIfNull(mainJob);

        var relatedJobs = allJobsInFamily.Where(j => j.Id != jobId).ToList();

        var archivedLinks = await Context.TucJobArchives
            .Where(j => returnLinkIds.Contains(j.UcjbId))
            .Select(JobMappings.JobArchiveMapping)
            .TagWith("GetLiveJob - Archived Return Links")
            .ToListAsync(cancellationToken);

        var allJobs = new List<JobViewModel> { mainJob };
        allJobs.AddRange(relatedJobs);

        await JobMappings.EnrichJobsWithCollectionsAsync(allJobs, _contextFactory, _infoService);

        if (archivedLinks.Count > 0)
        {
            await JobMappings.EnrichArchivedJobsWithCollectionsAsync(archivedLinks, _contextFactory, _infoService);
            relatedJobs.AddRange(archivedLinks.Where(a => relatedJobs.All(r => r.Id != a.Id)));
        }

        return new JobGroupViewModel
        {
            Job = mainJob,
            RelatedJobs = relatedJobs
        };
    }

    private async Task<JobGroupViewModel> GetArchivedJobByIdAsync(int jobId, CancellationToken cancellationToken)
    {
        var familyRootId = await Context.TucJobArchives
            .Where(j => j.UcjbId == jobId)
            .Select(j => j.ParentId ?? j.UcjbId)
            .TagWith("GetArchivedJob - Family Root")
            .FirstOrDefaultAsync(cancellationToken);

        if (familyRootId == 0)
        {
            throw new KeyNotFoundException($"Archived job {jobId} not found");
        }

        var returnLinkIds = await ReturnLinks.JobIdsAsync(Context, jobId, [familyRootId, jobId], cancellationToken);

        var allJobsInFamily = await Context.TucJobArchives
            .Where(j => j.UcjbId == familyRootId || j.ParentId == familyRootId || returnLinkIds.Contains(j.UcjbId))
            .Select(JobMappings.JobArchiveMapping)
            .TagWith("GetArchivedJob - Family")
            .ToListAsync(cancellationToken);

        if (allJobsInFamily.Count == 0)
        {
            throw new KeyNotFoundException($"Archived job {jobId} not found");
        }

        var archivedJob = allJobsInFamily.FirstOrDefault(j => j.Id == jobId);
        ArgumentNullException.ThrowIfNull(archivedJob);
        var archivedJobRelatedJobs = allJobsInFamily.Where(j => j.Id != jobId).ToList();

        var liveLinks = await Context.TucJobs
            .Where(j => returnLinkIds.Contains(j.UcjbId))
            .Select(JobMappings.JobMappingCore())
            .TagWith("GetArchivedJob - Live Return Links")
            .ToListAsync(cancellationToken);

        var allJobs = new List<JobViewModel> { archivedJob };
        allJobs.AddRange(archivedJobRelatedJobs);

        await JobMappings.EnrichArchivedJobsWithCollectionsAsync(allJobs, _contextFactory, _infoService);

        if (liveLinks.Count > 0)
        {
            await JobMappings.EnrichJobsWithCollectionsAsync(liveLinks, _contextFactory, _infoService);
            archivedJobRelatedJobs.AddRange(liveLinks.Where(l => archivedJobRelatedJobs.All(r => r.Id != l.Id)));
        }

        return new JobGroupViewModel
        {
            Job = archivedJob,
            RelatedJobs = archivedJobRelatedJobs
        };
    }

    private static string GetScanDetail(int scanType) =>
        scanType switch
        {
            (int)ScanType.Sort or (int)ScanType.AlternateSort => "Sort",
            (int)ScanType.Run => "Run",
            (int)ScanType.InvalidRun => "InvalidRun",
            (int)ScanType.Transit => "Transit",
            (int)ScanType.InwardsDepot => "InwardsDepot",
            (int)ScanType.Pickup => "Pickup",
            (int)ScanType.InvalidPickup => "InvalidPickup",
            (int)ScanType.Transfer => "Transfer",
            _ => null
        };

    internal static string GetCourierDescription(int scanType,
        CourierLite? courier,
        CourierLite? transferTo,
        CourierLite? runViewerTransferTo,
        string runName) =>
        scanType switch
        {
            (int)ScanType.Transfer when courier?.UccrId == 999 =>
                $"Ops (Run Viewer){(runViewerTransferTo != null ? $" to {runViewerTransferTo.Value.Code} {runViewerTransferTo.Value.UccrName} {runViewerTransferTo.Value.UccrSurname}" : string.Empty)}",

            (int)ScanType.Transfer =>
                $"{courier?.Code} {courier?.UccrName} {courier?.UccrSurname}{(transferTo != null ? $" to {transferTo.Value.Code} {transferTo.Value.UccrName} {transferTo.Value.UccrSurname}" : string.Empty)}",

            (int)ScanType.InvalidRun =>
                $"{courier?.Code} {courier?.UccrName} - Run {runName?.ToUpper() ?? string.Empty}",

            (int)ScanType.InwardsDepot => $"{courier?.Code} {courier?.UccrName} {runName ?? string.Empty}",

            _ => $"{courier?.Code} {courier?.UccrName}"
        };

    public async Task UpdateClearListAreaOrderStatus(List<int> courierIds)
    {
        if (courierIds.Count == 0)
        {
            return;
        }

        var now = _clock.TenantNow;
        try
        {
            var jobCountsByCourier = await Context.TucJobs
                .Where(j => j.UcjbDate.Date == now.Date
                            && !j.UcjbVoid
                            && !j.UcjbJobDone
                            && j.UcjbCourierId.HasValue
                            && courierIds.Contains(j.UcjbCourierId.Value))
                .GroupBy(j => j.UcjbCourierId!.Value)
                .Select(g => new { CourierId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CourierId, x => x.Count);

            var nonPickedUpCountsByCourier = await Context.TucJobs
                .Where(j => j.UcjbDate.Date == now.Date
                            && !j.UcjbVoid
                            && !j.UcjbJobDone
                            && j.UcjbCourierId.HasValue
                            && courierIds.Contains(j.UcjbCourierId.Value)
                            && j.UcjbStatus != (int)JobStatus.PickedUp
                            && j.UcjbStatus != (int)JobStatus.LateDelivery)
                .GroupBy(j => j.UcjbCourierId!.Value)
                .Select(g => new { CourierId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.CourierId, x => x.Count);

            var couriersToSetRejected = new List<int>();
            var couriersToSetPickedUp = new List<int>();

            foreach (var courierId in courierIds)
            {
                var jobCount = jobCountsByCourier.GetValueOrDefault(courierId, 0);

                if (jobCount == 0)
                {
                    couriersToSetRejected.Add(courierId);
                }
                else
                {
                    var nonPickedUpCount = nonPickedUpCountsByCourier.GetValueOrDefault(courierId, 0);
                    if (nonPickedUpCount == 0)
                    {
                        couriersToSetPickedUp.Add(courierId);
                    }
                }
            }

            if (couriersToSetRejected.Count > 0)
            {
                await Context.TblClearListAreaOrders
                    .Where(c => couriersToSetRejected.Contains(c.CourierId))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.Status, (int)JobStatus.Rejected)
                        .SetProperty(c => c.OrderTime, now));
            }

            if (couriersToSetPickedUp.Count > 0)
            {
                await Context.TblClearListAreaOrders
                    .Where(c => couriersToSetPickedUp.Contains(c.CourierId))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.Status, (int)JobStatus.PickedUp)
                        .SetProperty(c => c.OrderTime, now));
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "{Message}",
                ErrorMessageStringFormatter.FormatForLogging(e, nameof(JobRepository),
                    nameof(UpdateClearListAreaOrderStatus)));
            throw;
        }
    }

    private async Task<int> AssignCourierToJobsAsync(IReadOnlyCollection<int> jobIds, int courierId)
    {
        if (await AllocationRules.RefusalAsync(Context, jobIds, courierId) is { } refusal)
        {
            throw new AllocationRefusedException(refusal);
        }

        await InternationalHoldRules.EnsureReleasableAsync(Context, jobIds);

        var tenantTime = _clock.TenantNow;
        var dispatcherStaffId = _infoService.GetStaffId();

        return await Context.TucJobs
            .Where(j => jobIds.Contains(j.UcjbId))
            .ExecuteUpdateAsync(setters =>
                setters.AssignToCourier(courierId, dispatcherStaffId > 0 ? dispatcherStaffId : null, tenantTime));
    }

    private sealed record PodState(
        bool Done,
        string PodName,
        DateTime? ComplTime,
        int? LeaveId,
        int? PrivateBusiness,
        byte[] Signature,
        byte[] Photo,
        int? Status);


    private sealed class ItemLine
    {
        public int Items { get; init; }
        public double Weight { get; init; }
    }

    /// <summary>
    /// Lightweight courier projection — only the fields the scan-list description
    /// needs, so the query doesn't materialise whole TucCourier rows.
    /// </summary>
    internal readonly record struct CourierLite(int UccrId, string Code, string UccrName, string UccrSurname);
}