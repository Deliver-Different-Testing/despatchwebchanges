#nullable enable
namespace DespatchWeb.Models;

/// <summary>
/// What a gross bulk price upload sees for one job: its current amount and whether the upload would refuse it.
/// Archived jobs are included; an archived job is refused only when it is both locked and invoiced, a live job when it is locked.
/// </summary>
public sealed record BulkPriceTarget(int JobId, string? JobNo, decimal Amount, bool IsArchived, bool Refused);
