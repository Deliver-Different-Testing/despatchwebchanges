#nullable enable annotations
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Models;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.RequestModels;

namespace DespatchWeb.Interfaces;

public interface IJobCommandRepository
{
    Task<IReadOnlySet<int>> UpdateManualPriceAsync(IReadOnlyList<JobManualPriceModel> data);
    Task UpdateJobVoidStatusAsync(IReadOnlyList<int> jobIds);

    /// <summary>
    /// Moves job 1's POD state onto job 2 (exchanging when both are done) in one save, with journey rows.
    /// </summary>
    Task SwapPodStateAsync(int jobId1, int jobId2);
    Task ReDispatchSelectedJobsAsync(IReadOnlyList<int> jobIds);
    Task ReSendSelectedJobsAsync(IReadOnlyList<int> jobIds);
    Task ReAssignSelectedJobsAsync(IReadOnlyList<int> jobIds);
    Task SetFirstJobAsync(int jobId, int courierId);

    Task UpdatePodDetailsAsync(UpdatePodDetailsRequest data);

    Task ReSendAllJobsAsync(int courierId);

    Task ResetLateEventAsync(int jobId, int lateEventType);

    Task LatePickupAsync(
        int jobId,
        string bookedSpeed,
        string notifiedSpeed,
        int late,
        bool calculationRequired
    );

    Task LateDeliveryAsync(
        int jobId,
        string bookedSpeed,
        string notifiedSpeed,
        int late,
        bool calculationRequired
    );

    Task RestoreSplitJobsAsync(IReadOnlyList<int> jobIds);
    Task RestoreJobsAsync(IReadOnlyList<int> jobIds);
    Task VoidJobAsync(VoidJobRequest data);
    Task VoidArchivedJobAsync(VoidJobRequest data);

    Task ChangeArchivedJobCourierAsync(int jobId, int newCourierId);
    Task VoidBulkJobAsync(VoidBulkJobRequest data);
    Task<string> UnSplitJobAsync(int jobId);

    Task<int> AddJobPriceBreakdownAsync(ChargeViewModel viewModel, bool isArchived = false);
    /// <returns>False when no charge with that id belongs to the job, so nothing changed.</returns>
    Task<bool> UpdateJobPriceBreakdownAsync(ChargeViewModel viewModel, bool isArchived = false);

    /// <returns>False when no charge with that id belongs to the job, so nothing was deleted.</returns>
    Task<bool> DeleteJobPriceBreakdownAsync(int chargeId, int jobId, bool isArchived = false, string reason = null, bool suppressRuleCharge = false);
    Task UpdateSplitPricingBreakdownAsync(UpdateSplitPricingBreakdownRequest request);

    Task UpdateJobWeightAsync(int jobId, decimal weight);

    Task UpdateDeliveryAddressAsync(UpdateAddressRequest request);
    Task UpdatePickupAddressAsync(UpdateAddressRequest request);
    Task UpdateBulkJobAddressAsync(UpdateAddressRequest request, AddressType addressType);

    Task UpdateJobAsync(
        int jobId,
        JobProperty field,
        string value
    );

    Task<int?> UpdateWaitedMinutesFromArrivalAsync(int jobId, JobProperty property);

    Task UpdateBulkJobAsync(
        int bulkJobId,
        JobProperty property,
        string value);

    Task<IReadOnlyList<string>> ReleaseBulkJobByIdAsync(int bulkJobId);

    Task<QuickAddJobResult> QuickAddJobAsync(JobCreateViewModel request);
    Task AddInterCourierChargeAsync(InterCourierChargeViewModel viewModel);

    Task AddEntityAsync<T>(T entity) where T : class;

    Task UpdateJobNoteAsync(int jobId, string note);

    Task RateJobUsAsync(RateJobUsDto dto);

    Task UpdatePackagesForJobAsync(int jobId, IReadOnlyList<ParcelDimensions> parcels,
        bool? calculateDimsOncePerJob = null);

    Task UpdatePackagesForBulkJobAsync(int bulkJobId, IReadOnlyList<ParcelDimensions> parcels,
        bool? calculateDimsOncePerJob = null);

    Task<bool> ApplyWebQtyUpdateAsync(int jobId);

    Task UpdateJobReadStatusAsync(int jobId, bool hasBeenRead);

    Task SaveChangesAsync();
    Task BulkUpdateReadStatusAsync(BulkReadUpdateRequestModel data);
    Task AddPackagesToJobAsync(int effectiveJobId, List<TucJobItem> items);
    Task UpdateUrgentJobRateAsync(int jobId, decimal rate, JobType jobType, string? pricingBreakdown = null);

    Task SetJobRatedManuallyAsync(int jobId, bool isBooking, bool ratedManually);

    /// <summary>
    /// The pricing breakdown type for a free-text line name, from the database's own resolver
    /// (<c>dbo.PB_fncResolveType</c>), so a line the app writes directly is typed the same way as one rating writes.
    /// </summary>
    Task<int?> ResolvePricingBreakdownTypeIdAsync(string chargeName, bool isAccessorial);

    /// <summary>
    /// Records staff-entered pricing miles on a job (or reverts to calculated miles when
    /// <paramref name="miles"/> is null) and writes a journey entry carrying the reason. Does not re-rate.
    /// </summary>
    Task SetManualMilesAsync(int jobId, decimal? miles, string reason);

    /// <summary>
    /// Records a staff correction of a live linked stop's billed miles, or of the miles its driver pay uses when
    /// <paramref name="forDriverPay"/> (null reverts to the billed miles), with a journey entry carrying the reason.
    /// Returns the parent job id. Does not re-price.
    /// </summary>
    Task<int> SetStopMilesAsync(int stopJobId, decimal? miles, bool forDriverPay, string reason);

    /// <summary>Stores a linked stop's default miles added and the route key they were measured for; a manual figure is left alone.</summary>
    Task SetLinkedStopDefaultMilesAsync(int stopJobId, decimal miles, string routeKey);

    /// <summary>Stores a linked stop's charge (excluding fuel), fuel and driver pay so its header matches its price lines.</summary>
    Task SetLinkedStopChargesAsync(int stopJobId, decimal amount, decimal fuel, decimal courierPayment, decimal courierFuel);

    /// <summary>Replaces a linked stop's non-accessorial price lines with the given "Name=charge~cost" lines.</summary>
    Task SetLinkedStopPricingBreakdownAsync(int stopJobId, string pricingBreakdown);
    Task SimpleRepriceJobManualAsync(SimpleRepriceJobModel data);
    Task<decimal> RepriceJobWithBaseAmountAsync(RepriceJobWithBaseAmountModel data);
    Task AssignCourierToJobAsync(IReadOnlyList<int> jobIds, int courierId);
    Task AssignCourierToChildJobsAsync(IReadOnlyList<int> jobIds, InternalJobStatus internalStatus);

    /// <summary>
    /// Gives an open, non-child job to a courier only if it is still unassigned: the claim and the clear-list reset
    /// commit together or not at all. A dispatcher's allocation always wins.
    /// </summary>
    Task<CourierClaimOutcome> ClaimJobForCourierAsync(int jobId, int courierId, int staffId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves a forward-dated job the courier holds to the tenant's today: the date changes and the ready and deliver-by times
    /// keep their time of day. Nothing is ever moved backwards or set to now.
    /// </summary>
    Task<CourierMoveOutcome> MoveJobToTodayForCourierAsync(int jobId, int courierId, int staffId, CancellationToken cancellationToken = default);

    Task<CreateMinimalTucJobResponse> CreateMinimalTucJobAsync(CreateMinimalTucJobInputModel data,
        CancellationToken cancellationToken = default);

    /// <summary>The next job number for the signed-in staff member and service (NET_stpJob_Insert_JobNumber).</summary>
    Task<string> GenerateJobNumberAsync(int jobTypeId);
}