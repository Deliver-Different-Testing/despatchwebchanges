namespace DespatchWeb.Interfaces;

public interface ILinkedStopMilesService
{
    /// <summary>
    /// Re-measures and stores the default miles added for each non-manual linked stop of the parent job,
    /// since a stop being added or voided changes its neighbours' detours.
    /// </summary>
    Task RecalculateAsync(int parentJobId);

    /// <summary>Recalculates the parent's linked stops after the given job was voided; a job with no parent is ignored and failures are logged, not thrown.</summary>
    Task RecalculateAfterVoidAsync(int voidedJobId);

    /// <summary>Rebuilds one linked stop's price lines from its stored miles when the parent's rate charges for stop mileage.</summary>
    Task RepriceStopAsync(int parentJobId, int stopJobId);
}
