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
                .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbToAddr, j.UcjbStatus })
                .ToListAsync()
            : await Context.TucJobs
                .Where(j => j.ParentId == jobId && j.JobRelationshipTypeId == LinkedStopType && !j.UcjbVoid)
                .OrderBy(j => j.UcjbId)
                .Select(j => new { j.UcjbId, j.UcjbNumber, j.UcjbToAddr, j.UcjbStatus })
                .ToListAsync();

        return stops
            .Select((s, i) => new LinkedStopDto
            {
                StopNumber = i + 1,
                JobId = s.UcjbId,
                JobNumber = s.UcjbNumber,
                Address = s.UcjbToAddr,
                Status = s.UcjbStatus
            })
            .ToList();
    }
}
