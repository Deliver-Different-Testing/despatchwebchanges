namespace DespatchWeb.Models.RequestModels;

/// <summary>
/// Staff correction of a linked stop's billed miles, or (with <see cref="ForDriverPay"/>) of the miles its driver
/// pay is worked from. A null <see cref="Miles"/> reverts the billed miles to the calculated detour, or the driver
/// pay miles to the billed miles.
/// </summary>
public sealed class SetStopMilesModel
{
    public int JobId { get; init; }

    public decimal? Miles { get; init; }

    public bool ForDriverPay { get; init; }

    public string? Reason { get; init; }

    public string? Validate(PricingReasonMode mode)
    {
        if (JobId <= 0)
        {
            return "A job is required";
        }

        if (Miles is < 0 or > SetManualMilesModel.MaxMiles)
        {
            return $"Miles must be between 0 and {SetManualMilesModel.MaxMiles:0}";
        }

        return PricingReason.Validate(Reason, mode);
    }
}
