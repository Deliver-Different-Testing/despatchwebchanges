using DespatchWeb.Enums;

namespace DespatchWeb.Interfaces;

public interface IDispatchJobService
{
    Task DispatchJobsToCourierAsync(List<int> jobIds, int courierId);

    /// <summary>
    /// Assigns an open job to a courier on behalf of the voice agent, losing to any dispatcher who got there first.
    /// </summary>
    Task<CourierClaimOutcome> ClaimJobForCourierAsync(int jobId, int courierId, int staffId, CancellationToken cancellationToken = default);

    /// <summary>Moves a job the courier holds from a later day to today, on behalf of the voice agent. Times of day stay.</summary>
    Task<CourierMoveOutcome> MoveJobToTodayForCourierAsync(int jobId, int courierId, int staffId, CancellationToken cancellationToken = default);
}