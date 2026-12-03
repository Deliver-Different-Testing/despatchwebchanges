namespace DespatchWeb.Models.Dto;

public sealed class LinkedStopDto
{
    public int StopNumber { get; init; }
    public int JobId { get; init; }
    public string JobNumber { get; init; } = string.Empty;
    public string? Address { get; init; }
    public int? Status { get; init; }
    public int? MilesAdded { get; set; }
    public bool MilesAreManual { get; init; }

    [Newtonsoft.Json.JsonIgnore] public string? RouteKey { get; set; }
    [Newtonsoft.Json.JsonIgnore] public decimal? DriverPayDistance { get; init; }

    [Newtonsoft.Json.JsonIgnore] public decimal? DeliveryLatitude { get; init; }
    [Newtonsoft.Json.JsonIgnore] public decimal? DeliveryLongitude { get; init; }
}
