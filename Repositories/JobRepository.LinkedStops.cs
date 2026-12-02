using DespatchWeb.Models.Dto;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Repositories;

public partial class JobRepository
{
    private const int LinkedStopType = 13;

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
                .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbToAddr, j.UcjbStatus, j.DeliveryLatitude, j.DeliveryLongitude })
                .ToListAsync()
            : await Context.TucJobs
                .Where(j => j.ParentId == jobId && j.JobRelationshipTypeId == LinkedStopType && !j.UcjbVoid)
                .OrderBy(j => j.UcjbId)
                .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbToAddr, j.UcjbStatus, j.DeliveryLatitude, j.DeliveryLongitude })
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
                DeliveryLongitude = s.DeliveryLongitude
            })
            .ToList();
    }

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
