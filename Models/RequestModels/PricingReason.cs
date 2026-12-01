namespace DespatchWeb.Models.RequestModels;

/// <summary>The free-text reason staff give for a manual pricing change.</summary>
public static class PricingReason
{
    public const int MinLength = 3;
    public const int MaxLength = 200;

    public static string Normalize(string? reason) => reason?.Trim() ?? string.Empty;

    /// <summary>Returns the problem with the reason, or null when it is acceptable.</summary>
    public static string? Validate(string? reason) =>
        Normalize(reason).Length is < MinLength or > MaxLength
            ? $"A reason of {MinLength} to {MaxLength} characters is required"
            : null;
}
