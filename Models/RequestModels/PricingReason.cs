namespace DespatchWeb.Models.RequestModels;

/// <summary>Whether staff must give a reason for a manual pricing change (tenant setting).</summary>
public enum PricingReasonMode
{
    Optional,
    Required
}

/// <summary>The free-text reason staff give for a manual pricing change.</summary>
public static class PricingReason
{
    public const int MinLength = 3;
    public const int MaxLength = 200;

    public const string RequiredValue = "required";
    public const string OptionalValue = "optional";

    public static string Normalize(string? reason) => reason?.Trim() ?? string.Empty;

    /// <summary>Anything other than "required" (including null) is optional.</summary>
    public static PricingReasonMode ParseMode(string? value) =>
        string.Equals(value?.Trim(), RequiredValue, StringComparison.OrdinalIgnoreCase)
            ? PricingReasonMode.Required
            : PricingReasonMode.Optional;

    /// <summary>Returns the problem with the reason, or null when it is acceptable.</summary>
    public static string? Validate(string? reason, PricingReasonMode mode)
    {
        var length = Normalize(reason).Length;
        if (length > MaxLength)
        {
            return $"A reason can be at most {MaxLength} characters";
        }

        return mode == PricingReasonMode.Required && length < MinLength
            ? $"A reason of {MinLength} to {MaxLength} characters is required"
            : null;
    }
}
