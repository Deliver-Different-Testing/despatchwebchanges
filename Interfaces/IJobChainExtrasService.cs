namespace DespatchWeb.Interfaces;

public sealed record ChainToteExtras(int Totes, int Items, IReadOnlyList<string> Labels);

public sealed record ChainJobExtras(
    int JobId,
    ChainToteExtras? Tote,
    IReadOnlyList<string> Automations,
    int AutomationFailures,
    int WorkflowStepsDone,
    int NotificationsSent);

public interface IJobChainExtrasService
{
    /// <summary>
    /// Totes, automation runs, completed workflow steps and sent notifications for each leg of the
    /// job's family, for the Job Details chain picture. Live jobs only.
    /// </summary>
    /// <returns>One entry per leg that has anything to show; empty when the job is outside the caller's scope.</returns>
    Task<IReadOnlyList<ChainJobExtras>> GetAsync(int jobId, CancellationToken ct = default);
}
