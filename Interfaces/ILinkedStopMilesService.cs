namespace DespatchWeb.Interfaces;

public interface ILinkedStopMilesService
{
    /// <summary>
    /// Re-measures and stores the default miles added for each non-manual linked stop of the parent job,
    /// since a stop being added or voided changes its neighbours' detours.
    /// </summary>
    Task RecalculateAsync(int parentJobId);
}
