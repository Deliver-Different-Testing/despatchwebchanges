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

    /// <summary>Returns the first problem with the request, or null when it can be applied.</summary>
    public string? Validate()
    {
        if (JobId <= 0)
        {
            return "A job is required";
        }

        if (Miles is < 0 or > MaxMiles)
        {
            return $"Miles must be between 0 and {MaxMiles:0}";
        }

        return PricingReason.Validate(Reason);
    }
}
