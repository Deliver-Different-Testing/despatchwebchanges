#nullable enable
using DespatchWeb.Models.Returns;

namespace DespatchWeb.Interfaces;

public interface IReturnJobService
{
    /// <summary>
    /// Books a return to sender for <paramref name="outboundJobId"/>: a new, normally rated job from the outbound's
    /// delivery address back to its pick-up address, linked to it for display only.
    /// </summary>
    Task<ReturnJobResult> BookReturnAsync(int outboundJobId, ReturnJobRequest request, CancellationToken ct = default);

    /// <summary>The values the drawer opens with, or null when the job is not visible to the caller.</summary>
    Task<ReturnJobDraftView?> GetDraftAsync(int outboundJobId, CancellationToken ct = default);
}
