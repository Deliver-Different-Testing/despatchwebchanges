using DespatchWeb.Models.Accessorial;

namespace DespatchWeb.Interfaces;

public interface IAccessorialChargeService
{
    Task<IReadOnlyList<AccessorialChargeDto>> GetAvailableChargesAsync(int accessorialChargeGroupId, int jobId);
    Task<IReadOnlyList<JobAccessorialChargeDto>> GetAppliedChargesAsync(int jobId);
    Task AddChargesAsync(int jobId, List<JobAccessorialChargeCreateRequest> charges);
    Task<JobAccessorialChargeDto> UpdateChargeAsync(int jobAccessorialChargeId, JobAccessorialChargeUpdateRequest request);
    Task DeleteChargeAsync(int jobAccessorialChargeId, string reason);
    Task ReapplyRulesAsync(int jobId);
    Task<decimal> GetJobAmountAsync(int jobId);
    Task<IReadOnlyList<PortionJobInfoDto>> GetPortionJobsAsync(int parentJobId);
}
