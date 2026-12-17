namespace DespatchWeb.Models.Quotes;

public static class QuoteRules
{
    public const string Open = "Open";
    public const string Accepted = "Accepted";
    public const string Voided = "Voided";
    public const string Expired = "Expired";

    public static string StateOf(DateTime? acceptedUtc, DateTime? voidedUtc, string? voidReason, DateTime expiresUtc, DateTime utcNow)
    {
        if (acceptedUtc != null) return Accepted;
        if (voidedUtc != null) return voidReason == "Expired" ? Expired : Voided;
        return expiresUtc <= utcNow ? Expired : Open;
    }

    public static bool IsClosed(string state) => state is Expired or Voided;

    public static bool IsQuoteErrorNumber(int number) => number is >= 50201 and <= 50299;

    public static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    public static DateTime? Utc(DateTime? value) => value is null ? null : Utc(value.Value);

    public static bool IsStaffClientType(int? clientTypeId) => clientTypeId is 4 or 5;

    public const string CustomChargeAccessKey = "booking-custom-charge";

    public const int MaxCustomChargeDescription = 100;

    public static string? ValidateCustomCharge(string? description, decimal amount)
    {
        if (string.IsNullOrWhiteSpace(description)) return "A custom charge needs a description.";
        if (description.Trim().Length > MaxCustomChargeDescription) return $"The description can be at most {MaxCustomChargeDescription} characters.";
        if (description.Contains("fuel", StringComparison.OrdinalIgnoreCase)) return "The description can't contain the word Fuel (it would be counted as fuel).";
        if (amount == 0) return "A custom charge needs an amount.";
        return null;
    }
}
