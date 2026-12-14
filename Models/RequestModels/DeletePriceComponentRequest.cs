namespace DespatchWeb.Models.RequestModels;

public sealed class DeletePriceComponentRequest
{
    public int JobId { get; init; }
    public int ChargeId { get; init; }
    public bool IsArchived { get; init; }
    public string Reason { get; init; }

    /// <summary>Also record a suppression so a distance-rule charge removed this way is not re-added on re-rate.</summary>
    public bool SuppressRuleCharge { get; init; }
}