using DespatchWeb.Constants;
using DespatchWeb.EntityClasses;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Helpers;

/// <summary>
/// Client Driver allocation rules (ClientType 7, a customer dispatching its own fleet). A Client Driver courier
/// (NpAgentId on an agent with AgentKind 'ClientDriver') only takes that account's jobs, and that account's jobs only
/// go to its own couriers, whoever allocates. Reads ignore the scope filters on purpose: the caller's visibility of
/// the ids is RequireScope's job; this is about which courier may hold which job.
/// </summary>
public static class AllocationRules
{
    public const string ClientDriverCourierRefusal = "Client drivers can only take their own account's jobs.";
    public const string ClientDriverJobRefusal =
        "This job belongs to a client driver account. Only that account's drivers can take it.";

    /// <returns>The refusal message, or null when the allocation is allowed.</returns>
    public static async Task<string?> RefusalAsync(DespatchContext db, IReadOnlyCollection<int> jobIds, int courierId,
        bool archived = false, CancellationToken cancellationToken = default)
    {
        if (courierId <= 0)
        {
            return null;
        }

        var jobAgents = jobIds.Count == 0 ? []
            : archived
                ? await JobAgentsAsync(db.TucJobArchives.IgnoreQueryFilters()
                    .Where(j => jobIds.Contains(j.UcjbId)).Select(j => j.NpAgentId), db, cancellationToken)
                : await JobAgentsAsync(db.TucJobs.IgnoreQueryFilters()
                    .Where(j => jobIds.Contains(j.UcjbId)).Select(j => j.NpAgentId), db, cancellationToken);

        return await RefusalForAsync(db, jobAgents, courierId, cancellationToken);
    }

    private static async Task<string?> RefusalForAsync(DespatchContext db, IReadOnlyCollection<JobAgent> jobAgents,
        int courierId, CancellationToken cancellationToken)
    {
        if (courierId <= 0)
        {
            return null;
        }

        var courier = await db.TucCouriers.IgnoreQueryFilters()
            .Where(c => c.UccrId == courierId)
            .Select(c => new
            {
                c.NpAgentId,
                IsClientDriver = db.TucAgents.Any(a => a.UcagId == c.NpAgentId && a.AgentKind == AgentKinds.ClientDriver)
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (courier is null)
        {
            return null;
        }

        if (db.CurrentIsClientDriver && courier.NpAgentId != db.CurrentNpAgentId)
        {
            return ClientDriverCourierRefusal;
        }

        if (courier.IsClientDriver && jobAgents.Any(j => j.NpAgentId != courier.NpAgentId))
        {
            return ClientDriverCourierRefusal;
        }

        return jobAgents.Any(j => j.IsClientDriver && j.NpAgentId != courier.NpAgentId)
            ? ClientDriverJobRefusal
            : null;
    }

    /// <summary>The same rules for a recurring booking's default courier (tucJobBooking).</summary>
    public static async Task<string?> BookingRefusalAsync(DespatchContext db, int bookingId, int courierId,
        CancellationToken cancellationToken = default)
    {
        var bookingAgents = await JobAgentsAsync(db.TucJobBookings.IgnoreQueryFilters()
            .Where(b => b.UcbkId == bookingId).Select(b => b.NpAgentId), db, cancellationToken);
        return await RefusalForAsync(db, bookingAgents, courierId, cancellationToken);
    }

    private static Task<List<JobAgent>> JobAgentsAsync(IQueryable<int?> npAgentIds, DespatchContext db,
        CancellationToken cancellationToken) =>
        npAgentIds
            .Select(id => new JobAgent(id,
                db.TucAgents.Any(a => a.UcagId == id && a.AgentKind == AgentKinds.ClientDriver)))
            .ToListAsync(cancellationToken);

    private sealed record JobAgent(int? NpAgentId, bool IsClientDriver);
}
