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

    /// <summary>Returns the problem with a reason that may be left blank, or null when it is acceptable. A blank reason, or any reason up to <see cref="MaxLength"/> characters, is accepted; the <see cref="MinLength"/> floor only applies where a reason is mandatory.</summary>
    public static string? ValidateOptional(string? reason) =>
        Normalize(reason).Length > MaxLength
            ? $"A reason can be at most {MaxLength} characters"
            : null;
}
