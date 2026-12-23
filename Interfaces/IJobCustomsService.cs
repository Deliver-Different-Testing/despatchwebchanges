#nullable enable
using DespatchWeb.EntityClasses;

namespace DespatchWeb.Interfaces;

public sealed record JobCustomsDetail(JobCustom Header, IReadOnlyList<JobCustomsCommodity> Lines);

public interface IJobCustomsService
{
    /// <returns>Null when the job has no customs.</returns>
    Task<JobCustomsDetail?> GetAsync(int jobId, CancellationToken ct = default);
}
