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

    /// <summary>Live jobs to add to the family: the outbound of this job when it is a return, and the returns of it.</summary>
    public static async Task<List<int>> LiveJobIdsAsync(DespatchContext context, int jobId,
        IReadOnlyCollection<int> familyIds, CancellationToken ct)
    {
        var outboundIds = await context.TucJobs
            .Where(j => j.UcjbId == jobId && j.InformationParentId != null && j.UcjbOurRef != null
                        && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.InformationParentId!.Value).ToListAsync(ct);
        var anchors = familyIds.Concat(outboundIds).Distinct().ToList();
        var returnIds = await context.TucJobs
            .Where(j => j.InformationParentId != null && anchors.Contains(j.InformationParentId.Value)
                        && j.UcjbOurRef != null && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.UcjbId).ToListAsync(ct);
        return outboundIds.Concat(returnIds).Where(id => id != jobId).Distinct().ToList();
    }

    public static async Task<List<int>> ArchivedJobIdsAsync(DespatchContext context, int jobId,
        IReadOnlyCollection<int> familyIds, CancellationToken ct)
    {
        var outboundIds = await context.TucJobArchives
            .Where(j => j.UcjbId == jobId && j.InformationParentId != null && j.UcjbOurRef != null
                        && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.InformationParentId!.Value).ToListAsync(ct);
        var anchors = familyIds.Concat(outboundIds).Distinct().ToList();
        var returnIds = await context.TucJobArchives
            .Where(j => j.InformationParentId != null && anchors.Contains(j.InformationParentId.Value)
                        && j.UcjbOurRef != null && j.UcjbOurRef.StartsWith(OurRefPrefix))
            .Select(j => j.UcjbId).ToListAsync(ct);
        return outboundIds.Concat(returnIds).Where(id => id != jobId).Distinct().ToList();
    }
}
