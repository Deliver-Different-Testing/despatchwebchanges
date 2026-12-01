namespace DespatchWeb.Models.Accessorial;

public sealed record AccessorialReasonEntry(
    int JobId,
    string OldValue,
    string NewValue,
    string Reason,
    int? StaffId);