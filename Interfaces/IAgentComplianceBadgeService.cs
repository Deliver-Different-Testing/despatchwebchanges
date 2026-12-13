#nullable enable
using DespatchWeb.Models;

namespace DespatchWeb.Interfaces;

public interface IAgentComplianceBadgeService
{
    /// <summary>
    /// The status badge for each agent on the tenant's chosen document type (Agents.BadgeDocumentTypeId).
    /// Agents with no badge are absent; the result is empty when no document type is chosen.
    /// </summary>
    Task<IReadOnlyDictionary<int, AgentComplianceBadge>> GetBadgesAsync(
        IReadOnlyCollection<int> agentIds, CancellationToken cancellationToken = default);
}
