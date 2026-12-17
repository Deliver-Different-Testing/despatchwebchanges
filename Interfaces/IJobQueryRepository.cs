#nullable enable

using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Models;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Models.Response;

namespace DespatchWeb.Interfaces;

public interface IJobQueryRepository
{
    /// <summary>True only for a branch-limited caller who cannot see the job. Everyone else always gets false.</summary>
    Task<bool> IsJobHiddenByBranchScopeAsync(int jobId);

    /// <summary>
    /// True only for a branch-limited caller when the S3 media key does not belong to a job they can see (a key whose job
    /// id cannot be read counts as hidden). Everyone else always gets false.
    /// </summary>
    Task<bool> IsJobMediaKeyHiddenByBranchScopeAsync(string key);

    Task<JobGroupViewModel> GetBulkJobDetailAsync(int bulkJobId);
    Task<DispatchJobViewModel> GetBulkDispatchJobDetailAsync(int bulkJobId);

    Task<JobSearchResult> BulkSearchAsync(PodSearchRequest data, CancellationToken cancellationToken = default);
    Task<JobSearchResult> PodSearchAsync(PodSearchRequest data, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<JobDownloadModel>> PodSearchDownloadAsync(
        IReadOnlyList<int> courierIds,
        IReadOnlyList<int> speedIds,
        string wild,
        string job,
        DateTime fromDate,
        DateTime toDate,
        IReadOnlyList<int> clientIds,
        int? jobId = null
    );

    /// <summary>As above, with the free-text term limited to the columns of the data classes in <paramref name="wildColumns"/>.</summary>
    Task<IReadOnlyList<JobDownloadModel>> PodSearchDownloadAsync(
        IReadOnlyList<int> courierIds,
        IReadOnlyList<int> speedIds,
        string wild,
        string job,
        DateTime fromDate,
        DateTime toDate,
        IReadOnlyList<int> clientIds,
        int? jobId,
        JobWildcardColumns wildColumns
    );

    Task<PriceDetailReportRaw> GetPriceDetailReportAsync(
        PriceDetailReportRequest request,
        CancellationToken ct = default);

    Task<(string ClientName, string ReferenceHeading)?> GetDailyChargeClientAsync(
        int clientId,
        CancellationToken ct = default);

    Task<IReadOnlyList<PerformanceSpendReportModel>> GetClientJobsReportDataAsync(ClientJobsReportRequest request);

    Task<JobSearchResult> CurrentJobListAsync(int courierId,
        DateTimeOffset startDate,
        DateTimeOffset endDate);

    Task<JobSearchResult> JobListAsync(
        JobQueryParams queryParams,
        bool isInternal,
        bool isUsTenant,
        string? clientIds,
        IReadOnlyList<int> selectedViewIds,
        int? selectedClearListId = null,
        CancellationToken cancellationToken = default);

    Task<int> MaxAutoLatePickupAlertAsync();
    Task<int> MaxAutoLateDeliveryAlertAsync();
    Task<decimal> GetJobAmountAsync(int jobId, bool isBooking);

    Task<IReadOnlyList<Suggestion>> GetSpeedsAsync();
    Task<IReadOnlyList<SpeedColour>> GetSpeedColoursAsync();
    Task<IReadOnlyList<Suggestion>> GetSpeedsBySearchTermAsync(string searchTerm);
    Task<IReadOnlyList<Suggestion>> GetActiveRoutesAsync();
    Task<IReadOnlyList<Suggestion>> GetContactsByClientIdAsync(int clientId);
    Task<IReadOnlyList<Lookup>> LeaveParcelLocationsAsync();
    Task<IReadOnlyList<UndeliverableLocation>> UndeliverableLocationsAsync();
    Task<IReadOnlyList<InternalStatus>> GetInternalStatusListAsync();
    Task<IReadOnlyList<Suggestion>> GetStatusListAsync();
    Task<IReadOnlyList<Suggestion>> EventTypeListAsync();

    Task<IReadOnlyList<ChargeViewModel>> GetJobPriceBreakdownAsync(int jobId, bool isPrebook, bool isArchived = false);

    Task<SplitPricingLockState> GetSplitPricingLockStateAsync(int parentJobId);

    Task<SplitPricingBreakdownDto?> GetSplitPricingBreakdownAsync(int jobId, bool isArchived = false);

    Task<IReadOnlyList<LinkedStopDto>> GetLinkedStopsAsync(int jobId, bool isArchived = false);
    Task<JobRouteCoordinates> GetRouteCoordinatesAsync(int jobId, bool isArchived = false);

    Task<SuggestedFuelChargeViewModel> GetSuggestedFuelChargeAsync(int jobId, decimal chargeAmount, bool isPrebook,
        bool isArchived = false);

    Task<IList<OpenJobResponse>> GetOpenJobsAsync(OpenJobsRequest parameters);

    Task<JobGroupViewModel> GetJobByIdAsync(int jobId, CancellationToken cancellationToken = default);
    Task<JobViewModel?> GetSingleJobById(int jobId);
    Task<JobViewModel?> GetJobWithoutMarkingReadAsync(int jobId);

    Task<IReadOnlyList<PodMediaLeg>> GetPodMediaLegsAsync(int jobId);

    Task<int?> GetLinkedJobIdForBulkJobAsync(int bulkJobId);

    Task<OverviewStatsViewModel> GetOverviewStatsAsync();

    Task<PaginatedResponse<DeliveryJob>> GetJobsForOverviewPageAsync(
        JobStatusGroup statusGroup,
        OverviewJobsRequest parameters,
        CancellationToken cancellationToken = default
    );

    Task<OverviewDeliveryMapResponse> GetOverviewLocationDataAsync(int jobId);

    Task<TucJobType> GetJobTypeByIdAsync(int speedId);

    Task<IReadOnlyList<AddressWithAgent>> GetClosestAirportsAsync(decimal latitude, decimal longitude);

    Task<bool> IsJobParentAsync(int jobId);
    Task<bool> IsBulkJobParent(int bulkJobId);
    Task<JobLateCallDto?> GetJobForLateCallAsync(int jobId);
    Task<JobRatingDetailsDto> GetJobDetailsForRatingAsync(int jobId);
    Task<JobRatingDetailsDtoNz> GetJobDetailsForRatingNzAsync(int jobId, bool isArchived);

    Task<JobRatingDetailsDto> GetJobDetailsForRatingAsync(DespatchContext context, int jobId);

    Task<JobRatingDetailsDtoNz> GetJobDetailsForRatingNzAsync(DespatchContext context, int jobId, bool isArchived);
    Task<JobRatingDetailsDtoNz> GetJobBookingDetailsForRatingNzAsync(int jobId);
    Task<IReadOnlyList<TimeZoneSuggestion>> GetTimeZoneOptions();
    Task<JobRatingDetailsDto> GetJobBookingDetailsForRatingAsync(int jobId);
    Task<bool> IsJobArchived(int jobId);

    Task<ArchivedCourierChangeEligibility?> GetArchivedCourierChangeEligibilityAsync(int jobId);
    Task<DispatchJobViewModel> GetDispatchJobDetailAsync(int jobId, CancellationToken cancellationToken = default);

    /// <summary>Whether the caller's scope can see this live or archived job.</summary>
    Task<bool> IsJobVisibleAsync(int jobId);

    /// <summary>Whether the caller's scope can see the job an S3 media/attachment key belongs to.</summary>
    Task<bool> IsMediaKeyVisibleAsync(string key);
    Task<bool> JobNumberExistsAsync(string jobNumber);

    /// <summary>The parent job's extra charge set and distance-rate figures a linked stop is priced from; null when it can't be rated.</summary>
    Task<DD_fncJob_StopChargeBasisResult?> GetStopChargeBasisAsync(int parentJobId);

    Task<decimal> GetNationwideServiceRawPriceAsync(int? clientId, int? fromSuburbId,
        int? toSuburbId, int? speed, int? size, float? weight, int? quantity, int? type);

    Task<T> GetByIdAsync<T>(int id)
        where T : class;

    Task<IReadOnlyList<ScanDetailResult>> ScanList(DateTimeOffset? runDate, int jobId, bool isBulkJob);
    Task<bool> ValidatePodSwapAsync(string jobNumber);
    Task<SwapPodJob?> GetSwapPodJobAsync(string jobNumber);

    Task<IReadOnlyList<SwapPodCandidate>> SearchSwapPodCandidatesAsync(
        string? term, int? statusId, string? customer, DateTime? date, string? excludeJobNumber);

    Task<int?> GetJobIdByNumberAsync(string jobNumber);
    Task<string?> GetStaffNameAsync(int staffId);
    Task<decimal> GetTotalAmountFromBaseAsync(int jobId, decimal baseAmount);
    Task<decimal> GetJobRateUsAsync(RateJobUsDto dto);

    Task<IReadOnlyList<MultiSuggestion>> GetRelatedJobsMultiSelectListAsync(int jobId, bool isArchived,
        bool isBulkJob = false);

    Task<int?> GetJobParentIdAsync(int jobId);
    Task<Dictionary<int, JobCurrentAmountInfo>> GetJobCurrentAmountsAsync(IReadOnlyList<int> jobIds);

    /// <summary>Live and archived jobs a gross bulk price upload would look at, with whether it would refuse each one. Read only.</summary>
    Task<Dictionary<int, BulkPriceTarget>> GetBulkPriceTargetsAsync(IReadOnlyList<int> jobIds);

    Task<Dictionary<int, DateTime?>> GetJobCompletionTimesAsync(IReadOnlyList<int> jobIds);

    Task<IReadOnlyList<RestorePodDetail>> GetRestorePodDetailsAsync(IReadOnlyList<int> jobIds);

    Task<List<Suggestion>> GetActivePartnerOptionsAsync();
    Task<bool> IsPartnerJobAsync(int jobId);
    Task<bool> IsOutboundPartnerJobAsync(int jobId);
    Task<List<JobItemTypeDto>> GetJobItemTypesAsync(int? jobId, int? bulkJobId, int? bookingId = null);
}