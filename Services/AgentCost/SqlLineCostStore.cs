#nullable enable
using DespatchWeb.EntityClasses;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Services.AgentCost;

public sealed class SqlLineCostStore(IDbContextFactory<DespatchContext> contextFactory) : ILineCostStore
{
    public async Task<int?> GetParentIdAsync(int jobId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.TucJobs.Where(j => j.UcjbId == jobId).Select(j => j.ParentId).FirstOrDefaultAsync(ct);
    }

    public async Task<bool> JobHasAgentAsync(int jobId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.TucJobs.AnyAsync(j => j.UcjbId == jobId && j.AgentId != null, ct);
    }

    public async Task<int?> GetAgentIdAsync(int jobId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.TucJobs.Where(j => j.UcjbId == jobId).Select(j => j.AgentId).FirstOrDefaultAsync(ct);
    }

    public async Task<bool> IsQuoteAsync(int jobId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.TucJobs.AnyAsync(j => j.UcjbId == jobId && j.UcjbStatusNavigation.UcjsName == "Quote", ct);
    }

    public async Task SetLineCostAsync(int parentJobId, int? childJobId, string typeCode, decimal amountExGst, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        await context.Database.ExecuteSqlAsync(
            $"EXEC dbo.PB_stpSetLineCost @JobId = {parentJobId}, @ChildJobId = {childJobId}, @TypeCode = {typeCode}, @CostAmount = {amountExGst}, @CostSource = N'MANUAL', @IsFuel = 0",
            ct);
    }
}
