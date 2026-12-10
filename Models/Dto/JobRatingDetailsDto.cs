namespace DespatchWeb.Models.Dto;

public record JobRatingDetailsDto
{
    public int JobId { get; init; }
    public int? ClientId { get; init; }
    public int? FromId { get; init; }
    public int? ToId { get; init; }
    public int? SpeedId { get; init; }
    public bool IsPedal { get; init; }
    public bool IsVan { get; init; }
    public bool IsReturnJob { get; init; }
    public double? Weight { get; init; }
    public int? SizeId { get; init; }
    public bool IncludeFuelSurcharge { get; init; }
    public bool IsDirect { get; init; }
    public int? AcceptedJobTypeId { get; init; }
    public string OurRef { get; init; }
    public string RefA { get; init; }
    public string RefB { get; init; }
    public int Quantity { get; init; }
    public DateTime BookedDate { get; init; }

    // Coordinates - used for both US and non-US jobs
    public decimal PickupLat { get; init; }
    public decimal PickupLong { get; init; }
    public decimal DeliveryLat { get; init; }
    public decimal DeliveryLong { get; init; }

    // US-specific properties
    public string FromZip { get; init; }
    public string ToZip { get; init; }
    public bool DangerousGoods { get; init; }
    public int TotalPallets { get; init; }
    public int ExtraStopOffs { get; init; }
    public decimal DryIceWeight { get; init; }
    public int PickupWaitTime { get; init; }
    public int DeliveryWaitTime { get; init; }

    // Flight-specific properties
    public int? FromAirportId { get; init; }
    public int? ToAirportId { get; init; }
    public int? FromAgentId { get; init; }
    public int? ToAgentId { get; init; }

    // Client-specific rate information
    public decimal ClientDiscount { get; init; }

    public decimal? Cubic { get; init; }
    public bool IsManuallyRated { get; init; }
    public bool? IsPrebook { get; init; }
    
    public bool CalculateDimsOncePerJob { get; init; }

    public decimal? StoredTotalDistance { get; init; }
    public string? StoredTotalDistanceRouteKey { get; init; }
    public decimal? StoredOutsidePerimeterDistance { get; init; }
    public bool TotalDistanceIsManual { get; init; }
    public decimal? PreviousRate { get; init; }

    /// <summary>
    /// When set, bypasses the GetJobTypeByIdAsync DB lookup in CalculateJobRateUsAsync.
    /// Used by split job re-rating where all children share the same speed.
    /// </summary>
    public bool? IsFlightSpeed { get; init; }

    /// <summary>
    /// When set, bypasses the DoesAddressMatchAirportAsync DB query for the pickup address.
    /// </summary>
    public bool? PrecomputedIsFromAddressAirport { get; init; }

    /// <summary>
    /// When set, bypasses the DoesAddressMatchAirportAsync DB query for the delivery address.
    /// </summary>
    public bool? PrecomputedIsToAddressAirport { get; init; }

    /// <summary>
    /// Bulk run schedule ID — only set for Bulk Schedule jobs where the ID is directly available.
    /// TucJobBooking and TblBulkJob have ScheduleId; live TucJob only has ScheduleName (requires lookup).
    /// </summary>
    public int? BulkScheduleId { get; init; }

    public DateTime? CreatedTime { get; init; }
}
