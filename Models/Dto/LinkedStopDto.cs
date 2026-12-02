namespace DespatchWeb.Models.Dto;

public sealed class LinkedStopDto
{
    public int StopNumber { get; init; }
    public int JobId { get; init; }
    public string JobNumber { get; init; } = string.Empty;
    public string? Address { get; init; }
    public int? Status { get; init; }
}
