using DespatchWeb.EntityClasses;
using DespatchWeb.Models.Dto;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Repositories;

public partial class JobRepository
{
    private const int LinkedStopType = 13;

    public async Task<DD_fncJob_StopChargeBasisResult?> GetStopChargeBasisAsync(int parentJobId)
    {
        var details = await GetJobDetailsForRatingAsync(parentJobId);
        if (!details.ClientId.HasValue || !details.SpeedId.HasValue || !details.SizeId.HasValue)
        {
            return null;
        }

        var cubicList = await GetCubicListAsync(parentJobId);

        return await Context.DD_fncJob_StopChargeBasis(
                details.ClientId, int.TryParse(details.FromZip, out var fromZip) ? fromZip : null, null,
                details.PickupLat, details.PickupLong,
                int.TryParse(details.ToZip, out var toZip) ? toZip : null, null,
                details.DeliveryLat, details.DeliveryLong,
                details.StoredTotalDistance ?? 0, (decimal)(details.Weight ?? 0), details.Quantity, details.Cubic,
                details.TotalPallets, 0, details.BookedDate, details.SizeId, details.DangerousGoods,
                details.DryIceWeight, details.PickupWaitTime, details.DeliveryWaitTime, null, null, true, false,
                cubicList, details.SpeedId)
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<LinkedStopDto>> GetLinkedStopsAsync(int jobId, bool isArchived = false)
    {
        if (Context.CurrentIsNetworkPartner)
        {
            return [];
        }

        var stops = isArchived
            ? await Context.TucJobArchives
                .Where(j => j.ParentId == jobId && j.JobRelationshipTypeId == LinkedStopType && !j.UcjbVoid)
                .OrderBy(j => j.UcjbId)
                .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbToAddr, j.UcjbStatus, j.DeliveryLatitude, j.DeliveryLongitude, j.TotalDistance, j.TotalDistanceIsManual, j.DriverPayDistance })
                .ToListAsync()
            : await Context.TucJobs
                .Where(j => j.ParentId == jobId && j.JobRelationshipTypeId == LinkedStopType && !j.UcjbVoid)
                .OrderBy(j => j.UcjbId)
                .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbToAddr, j.UcjbStatus, j.DeliveryLatitude, j.DeliveryLongitude, j.TotalDistance, j.TotalDistanceIsManual, j.DriverPayDistance })
                .ToListAsync();

        return stops
            .Select((s, i) => new LinkedStopDto
            {
                StopNumber = i + 1,
                JobId = s.UcjbId,
                JobNumber = s.UcjbNumber,
                Address = s.UcjbToAddr,
                Status = s.UcjbStatus,
                DeliveryLatitude = s.DeliveryLatitude,
                DeliveryLongitude = s.DeliveryLongitude,
                MilesAdded = s.TotalDistance.HasValue ? (int)Math.Round(s.TotalDistance.Value, MidpointRounding.AwayFromZero) : null,
                MilesAreManual = s.TotalDistanceIsManual,
                DriverPayDistance = s.DriverPayDistance
            })
            .ToList();
    }

    public async Task SetLinkedStopDefaultMilesAsync(int stopJobId, int miles, string routeKey) =>
        await Context.TucJobs
            .Where(j => j.UcjbId == stopJobId && j.JobRelationshipTypeId == LinkedStopType && !j.TotalDistanceIsManual)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.TotalDistance, (decimal?)miles)
                .SetProperty(j => j.TotalDistanceRouteKey, routeKey));

    public async Task SetLinkedStopPricingBreakdownAsync(int stopJobId, string pricingBreakdown) =>
        await Context.Procedures.DD_InsertPricingBreakdownAsync(
            jobID: stopJobId, prebookJobID: null, pricingBreakdown: pricingBreakdown, returnValue: new OutputParameter<int>());

    public async Task<JobRouteCoordinates> GetRouteCoordinatesAsync(int jobId, bool isArchived = false) =>
        isArchived
            ? await Context.TucJobArchives
                .Where(j => j.UcjbId == jobId)
                .Select(j => new JobRouteCoordinates(
                    new JobCoordinates(j.PickUpLatitude, j.PickUpLongitude),
                    new JobCoordinates(j.DeliveryLatitude, j.DeliveryLongitude)))
                .FirstOrDefaultAsync()
            : await Context.TucJobs
                .Where(j => j.UcjbId == jobId)
                .Select(j => new JobRouteCoordinates(
                    new JobCoordinates(j.PickUpLatitude, j.PickUpLongitude),
                    new JobCoordinates(j.DeliveryLatitude, j.DeliveryLongitude)))
                .FirstOrDefaultAsync();
}
