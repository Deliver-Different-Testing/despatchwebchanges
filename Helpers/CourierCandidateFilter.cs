using DespatchWeb.Constants;
using DespatchWeb.EntityClasses;

namespace DespatchWeb.Helpers;

/// <summary>
/// Tenant and DF Admin candidate lists (clear lists, maps, pickers) leave out Client Driver couriers: a customer's
/// own drivers never take tenant work. Agent-scoped sessions are already fenced to their own couriers by the global
/// filter. Not done in the global filter because a job's courier navigation would then vanish for tenant staff
/// opening a Client Driver job.
/// </summary>
public static class CourierCandidateFilter
{
    public static IQueryable<TucCourier> ForCandidateList(this IQueryable<TucCourier> couriers, DespatchContext db) =>
        db.CurrentIsAgentScoped
            ? couriers
            : couriers.Where(c => c.NpAgentId == null || c.NpAgent.AgentKind != AgentKinds.ClientDriver);
}
