#nullable enable
using DespatchWeb.EntityClasses;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Helpers;

/// <summary>
/// A return to sender is its own job, linked to the outbound by InformationParentId (never ParentId, which rolls
/// money up). The job detail shows each as a related job of the other so the dispatcher can move between them.
/// The void and bulk-family lists deliberately do not include these links: voiding one must not offer the other.
/// </summary>
public static class ReturnLinks
{
    public const string OurRefPrefix = "Return of ";

    /// <summary>
    /// Job ids to add to the family: the outbound of this job when it is a return, and the returns of it. A return is
    /// always a live job while its outbound may since have been archived, so both tables are read and the caller loads
    /// each id from whichever table holds it.
    /// </summary>
    public static async Task<List<int>> JobIdsAsync(DespatchContext context, int jobId,
        IReadOnlyCollection<int> familyIds, CancellationToken ct)
    {
        var liveOutbound = await context.TucJobs
            .Where(j => j.UcjbId == jobId && j.InformationParentId != null && j.UcjbOurRef != null
                        && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.InformationParentId!.Value).ToListAsync(ct);
        var archivedOutbound = await context.TucJobArchives
            .Where(j => j.UcjbId == jobId && j.InformationParentId != null && j.UcjbOurRef != null
                        && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.InformationParentId!.Value).ToListAsync(ct);
        var outboundIds = liveOutbound.Concat(archivedOutbound).Distinct().ToList();

        var anchors = familyIds.Concat(outboundIds).Distinct().ToList();
        var liveReturns = await context.TucJobs
            .Where(j => j.InformationParentId != null && anchors.Contains(j.InformationParentId.Value)
                        && j.UcjbOurRef != null && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.UcjbId).ToListAsync(ct);
        var archivedReturns = await context.TucJobArchives
            .Where(j => j.InformationParentId != null && anchors.Contains(j.InformationParentId.Value)
                        && j.UcjbOurRef != null && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.UcjbId).ToListAsync(ct);

        return outboundIds.Concat(liveReturns).Concat(archivedReturns).Where(id => id != jobId).Distinct().ToList();
    }
}
