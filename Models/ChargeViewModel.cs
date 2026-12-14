using System.ComponentModel.DataAnnotations;

namespace DespatchWeb.Models;

public sealed class ChargeViewModel
{
    public int ChargeId { get; init; }

    [Required(ErrorMessage = "Charge name is required")]
    [StringLength(100, ErrorMessage = "Charge name cannot exceed 100 characters")]
    public string Name { get; init; }
    public decimal Amount { get; init; }
    public int? JobId { get; init; }
    public int? PrebookJobId { get; init; }
    public decimal? CostAmount { get; init; }
    public int? ChildJobId { get; init; }
    public bool IsArchived { get; init; }
    public string Reason { get; init; }

    /// <summary>True when this line is a distance-rule accessorial charge the user may choose to keep off the job.</summary>
    public bool CanSuppressRule { get; init; }
}
