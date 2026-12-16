#nullable enable
namespace DespatchWeb.Models.Returns;

/// <summary>The outbound job as the return builder needs it, whether it came from tucJob or the archive.</summary>
public sealed record OutboundJob
{
    public required int Id { get; init; }
    public required string Number { get; init; }
    public bool IsArchived { get; init; }
    public bool Void { get; init; }
    public int? ClientId { get; init; }
    public int? ContactId { get; init; }
    public string? BookedBy { get; init; }
    public int? SpeedId { get; init; }
    public int? VehicleSizeId { get; init; }
    public double? TypeId { get; init; }
    public string? RefA { get; init; }
    public string? RefB { get; init; }
    public string? OurRef { get; init; }
    public required AddressViewModel Pickup { get; init; }
    public required AddressViewModel Delivery { get; init; }
    public string? PickupContactName { get; init; }
    public string? PickupContactPhone { get; init; }
    public string? DeliverToContactName { get; init; }
    public string? DeliverToContactPhone { get; init; }
    public int? ParentId { get; init; }
    public int? InformationParentId { get; init; }
    public int? RouteId { get; init; }
    public int? AgentId { get; init; }
    public byte? NationwideLegRole { get; init; }
    public decimal? Cubic { get; init; }
    public int? DgClass { get; init; }
    public decimal? DryIceWeight { get; init; }
    public int? AccessorialChargeGroupId { get; init; }
    public bool? PrivateRes { get; init; }
    public int? DepotId { get; init; }
    public short? Quantity { get; init; }
    public double? Weight { get; init; }
}

public sealed record OutboundItemType(int ItemTypeId, int Quantity);

/// <summary>One parcel line of the outbound, copied to the return as it stands.</summary>
public sealed record OutboundItem(
    int Items,
    double Weight,
    double? Length,
    double? Height,
    double? Depth,
    bool? Pu,
    bool? Do,
    int? DgClass,
    string? Notes,
    bool? PrivateRes,
    decimal? Cubic,
    IReadOnlyList<OutboundItemType> ItemTypes);

/// <summary>Everything is optional: a missing value means "use the outbound's".</summary>
public sealed record ReturnJobRequest
{
    public int? SpeedId { get; init; }
    public int? VehicleSizeId { get; init; }
    public AddressViewModel? From { get; init; }
    public AddressViewModel? To { get; init; }
    public DateTime? ReadyTime { get; init; }
    public int? ContactId { get; init; }
    public string? RefA { get; init; }
    public string? RefB { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed record ReturnJobDraft(
    CreateMinimalTucJobInputModel Input,
    int? ContactId,
    int InformationParentId,
    string OurRef);

public sealed record ReturnJobResult(bool Success, int? JobId, string? JobNumber, decimal? Amount, bool RateFailed, string? Message, int? StatusCode = null);

/// <summary>What the Return to sender drawer opens with: the outbound's values, ready to be checked.</summary>
public sealed record ReturnJobDraftView(
    int JobId,
    string JobNumber,
    int? ClientId,
    string? AccountName,
    int? ContactId,
    string? ContactName,
    AddressViewModel From,
    AddressViewModel To,
    int? SpeedId,
    int? VehicleSizeId,
    string ParcelSummary,
    string? RefA,
    string? RefB,
    string? DepotName,
    AddressViewModel? Depot,
    string? Ineligible);
