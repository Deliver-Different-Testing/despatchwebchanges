namespace DespatchWeb.Models.RequestModels;

/// <summary>
/// Staff correction of the miles a job is priced on. A null <see cref="Miles"/> reverts the job to the
/// calculated route miles.
/// </summary>
public sealed class SetManualMilesModel
{
    public const decimal MaxMiles = 10000m;

    public int JobId { get; init; }

    public decimal? Miles { get; init; }

    public string? Reason { get; init; }

    /// <summary>Returns the first problem with the request, or null when it can be applied. <paramref name="unit"/> names the distance unit in messages.</summary>
    public string? Validate(PricingReasonMode mode, string unit = "miles")
    {
        if (JobId <= 0)
        {
            return "A job is required";
        }

        if (Miles is < 0 or > MaxMiles)
        {
            return $"{char.ToUpper(unit[0])}{unit[1..]} must be between 0 and {MaxMiles:0}";
        }

        return PricingReason.Validate(Reason, mode);
    }
}
