#nullable enable

using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;

namespace DespatchWeb.Services;

/// <inheritdoc />
public sealed class PodMediaService(
    IJobQueryRepository jobRepository,
    IJobPhotoService jobPhotoService
) : IPodMediaService
{
    public Task<IReadOnlyList<S3PhotoInfo>> GetDeliveryMediaAsync(int jobId, int year, int month) =>
        GatherAsync(
            jobId, year, month,
            JobLegRole.FinalMileDelivery,
            leg => leg.CompletedTime,
            jobPhotoService.GetDeliveryPhotosAsync,
            preferredLegsOnly: true);

    public Task<IReadOnlyList<S3PhotoInfo>> GetPickupMediaAsync(int jobId, int year, int month) =>
        GatherAsync(
            jobId, year, month,
            JobLegRole.LinehaulPickup,
            leg => leg.PickUpTime ?? leg.CompletedTime ?? leg.DispatchedTime,
            jobPhotoService.GetPickupPhotosAsync);

    public async Task<DateTime?> GetCollectionPickUpTimeAsync(int jobId)
    {
        var legs = await jobRepository.GetPodMediaLegsAsync(jobId);

        return legs
            .Where(leg => JobLegRoles.FromJobNumber(leg.JobNumber) == JobLegRole.LinehaulPickup)
            .OrderBy(leg => leg.JobNumber, StringComparer.Ordinal)
            .Select(leg => leg.PickUpTime)
            .FirstOrDefault(time => time is not null);
    }

    /// <param name="jobId">The job whose legs are gathered.</param>
    /// <param name="fallbackYear">Year used for a leg with no reference timestamp.</param>
    /// <param name="fallbackMonth">Month used for a leg with no reference timestamp.</param>
    /// <param name="preferredRole">
    /// The leg whose media leads the result. Consumers take the first signature they find, so the
    /// final-mile signature has to beat a linehaul handover scrawl on a POD.
    /// </param>
    /// <param name="referenceTime">The timestamp that keys a leg's S3 month folder.</param>
    /// <param name="fetch">Retrieves media for a leg's job id, year and month.</param>
    /// <param name="preferredLegsOnly">
    /// Keeps only the preferred role's legs, or just the requested job when the family has none, so
    /// another leg's photos (e.g. depot handovers on a delivery POD) are never swept in.
    /// </param>
    private async Task<IReadOnlyList<S3PhotoInfo>> GatherAsync(
        int jobId,
        int fallbackYear,
        int fallbackMonth,
        JobLegRole preferredRole,
        Func<PodMediaLeg, DateTime?> referenceTime,
        Func<int, int, int, Task<IReadOnlyList<S3PhotoInfo>>> fetch,
        bool preferredLegsOnly = false)
    {
        var legs = await jobRepository.GetPodMediaLegsAsync(jobId);

        if (preferredLegsOnly)
        {
            var preferred = legs.Where(leg => JobLegRoles.FromJobNumber(leg.JobNumber) == preferredRole).ToList();
            legs = preferred.Count > 0 ? preferred : legs.Where(leg => leg.IsRequestedJob).ToList();
        }

        // A leg with no timestamp of its own falls back to the caller's month; one with neither is
        // dropped rather than probed under year 0.
        var lookups = legs
            .OrderBy(leg => LegRank(leg, preferredRole))
            .ThenBy(leg => leg.JobNumber, StringComparer.Ordinal)
            .Select(leg => (
                leg.JobId,
                Year: referenceTime(leg)?.Year ?? fallbackYear,
                Month: referenceTime(leg)?.Month ?? fallbackMonth))
            .Where(lookup => lookup.Year > 0)
            .ToList();

        var media = new List<S3PhotoInfo>();
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (legJobId, year, month) in lookups)
        {
            var found = await fetch(legJobId, year, month);
            media.AddRange(found.Where(item => seenKeys.Add(item.S3Key)));
        }

        return media;
    }

    private static int LegRank(PodMediaLeg leg, JobLegRole preferredRole)
    {
        if (JobLegRoles.FromJobNumber(leg.JobNumber) == preferredRole)
        {
            return 0;
        }

        return leg.IsRequestedJob ? 1 : 2;
    }
}