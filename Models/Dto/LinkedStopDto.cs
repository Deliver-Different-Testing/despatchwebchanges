using System.Text.Json.Serialization;

namespace DespatchWeb.Models.Dto;

public sealed class LinkedStopDto
{
    public int StopNumber { get; init; }
    public int JobId { get; init; }
    public string JobNumber { get; init; } = string.Empty;
    public string? Address { get; init; }
    public int? Status { get; init; }
    public int? MilesAdded { get; set; }

    [JsonIgnore] public decimal? DeliveryLatitude { get; init; }
    [JsonIgnore] public decimal? DeliveryLongitude { get; init; }
}
