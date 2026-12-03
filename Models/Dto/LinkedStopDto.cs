namespace DespatchWeb.Models.Dto;

public sealed class LinkedStopDto
{
    public int StopNumber { get; init; }
    public int JobId { get; init; }
    public string JobNumber { get; init; } = string.Empty;
    public string? Address { get; init; }
    public int? Status { get; init; }
    public decimal? MilesAdded { get; set; }
    public bool MilesAreManual { get; init; }
    public decimal? DriverPayDistance { get; init; }
    public decimal? BaseAmount { get; set; }
    public decimal? MilesAmount { get; set; }
    public decimal? FuelAmount { get; set; }
    public decimal? TotalAmount { get; set; }

    [Newtonsoft.Json.JsonIgnore] public string? RouteKey { get; set; }

    [Newtonsoft.Json.JsonIgnore] public bool HasCustomBreakdown { get; set; }

    [Newtonsoft.Json.JsonIgnore] public decimal? DeliveryLatitude { get; init; }
    [Newtonsoft.Json.JsonIgnore] public decimal? DeliveryLongitude { get; init; }
}
