#nullable enable
using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Services;

public sealed class JobCustomsService(IDbContextFactory<DespatchContext> contextFactory) : IJobCustomsService
{
    public async Task<JobCustomsDetail?> GetAsync(int jobId, CancellationToken ct = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);

        var header = await context.JobCustoms.AsNoTracking().FirstOrDefaultAsync(c => c.JobId == jobId, ct);
        if (header is null)
        {
            return null;
        }

        var lines = await context.JobCustomsCommodities.AsNoTracking()
            .Where(c => c.JobId == jobId)
            .OrderBy(c => c.LineNumber)
            .ToListAsync(ct);

        return new JobCustomsDetail(header, lines);
    }
}
