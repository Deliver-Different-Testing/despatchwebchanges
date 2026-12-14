using DespatchWeb.Models.Accessorial;

namespace DespatchWeb.Interfaces;

public interface IAccessorialChargeRepository
{
    Task<IReadOnlyList<AccessorialChargeDto>> GetAvailableChargesAsync(int accessorialChargeGroupId, int jobId);
    Task<IReadOnlyList<JobAccessorialChargeDto>> GetAppliedChargesAsync(int jobId);
    Task AddChargeAsync(int jobId, JobAccessorialChargeCreateRequest request, string userName, int? staffId = null);
    Task<JobAccessorialChargeDto> GetAppliedChargeWithDetailsAsync(int jobAccessorialChargeId);
    Task UpdateChargeAsync(int jobAccessorialChargeId, decimal calculatedAmount, decimal? overrideAmount, decimal? driverCalculatedAmount, decimal? driverOverrideAmount, decimal? inputValue, int itemCount, string notes, string userName, AccessorialReasonEntry reasonEntry = null);
    Task DeleteChargeAsync(int jobAccessorialChargeId, AccessorialReasonEntry reasonEntry = null, string userName = null);
    Task ApplyDistanceRulesAsync(int jobId, string userName, bool clearSuppressions = false);
    Task<decimal> GetJobAmountAsync(int jobId);
    Task<IReadOnlyList<PortionJobInfoDto>> GetPortionJobsAsync(int parentJobId);
    Task<decimal> GetTotalAppliedChargesAsync(int jobId);

    /// <summary>
    /// What DD_stpJob_ApplyDistanceAccessorials would add (new rule charges) minus remove (rule charges that no longer qualify) if the job were saved now.
    /// Used to preview a re-rate. Zero for a manually-rated or archived job, as the proc skips those.
    /// </summary>
    Task<decimal> GetDistanceRulePreviewAdjustmentAsync(int jobId);
}
