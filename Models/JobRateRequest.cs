namespace DespatchWeb.Models;

public sealed class JobRateRequest
{
    public int SpeedId { get; set; }
    public decimal? PickupLat { get; set; }
    public decimal? PickupLong { get; set; }
    public decimal? DeliveryLat { get; set; }
    public decimal? DeliveryLong { get; set; }

    /// <summary>
    /// When set, bypasses the GetJobTypeByIdAsync DB lookup in CalculateJobRateUsAsync.
    /// Used by split job re-rating where all children share the same speed.
    /// </summary>
    public bool? IsFlightSpeed { get; set; }

    public decimal? StoredMiles { get; set; }
    public string? StoredRouteKey { get; set; }
    public bool StoredMilesAreManual { get; set; }
    public decimal? StoredOutsideDistance { get; set; }

    /// <summary>Whether freshly measured miles may be written back to the job (live jobs only).</summary>
    public bool CanStoreMiles { get; set; }
}
