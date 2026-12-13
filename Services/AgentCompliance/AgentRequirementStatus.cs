#nullable enable
namespace DespatchWeb.Services.AgentCompliance;

public sealed class AgentRequirementStatus
{
    public string DocumentTypeName { get; set; } = string.Empty;
    public string Status { get; set; } = "missing";
    public string Source { get; set; } = "directory";
    public string? ExpiryDate { get; set; }
    public int? DaysUntilExpiry { get; set; }
    public bool IsExpiring { get; set; }
    public bool IsExpiringUrgent { get; set; }
    public bool IsExpired { get; set; }
    public bool IsOutOfDate { get; set; }
    public string? SourceText { get; set; }
    public DateTime? AsAtUtc { get; set; }
    public string? ConfirmedBy { get; set; }
}

public sealed record AgentConfirmationSnapshot(
    byte Status, string? StatusText, DateOnly? ExpiryDate, DateTime AsAtUtc, string Source, string? ByName);
