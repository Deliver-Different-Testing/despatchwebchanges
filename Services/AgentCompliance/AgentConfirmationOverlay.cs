#nullable enable
namespace DespatchWeb.Services.AgentCompliance;

// Same rule as the Configurator's AgentConfirmationOverlay. A verified, unexpired upload wins; otherwise the
// confirmation decides. A confirmation older than the stale limit reads as missing, flagged IsOutOfDate.
public static class AgentConfirmationOverlay
{
    public const int DefaultStaleDays = 14;

    public const byte Approved = 1;
    public const byte Pending = 2;
    public const byte NotApproved = 3;

    public static void Apply(
        AgentRequirementStatus req, int warnDays, int urgentDays,
        AgentConfirmationSnapshot confirmation, DateOnly today, int staleDays)
    {
        if (req is { Source: "upload", Status: "approved", IsExpired: false })
        {
            return;
        }

        req.ExpiryDate = null;
        req.DaysUntilExpiry = null;
        req.IsExpiring = false;
        req.IsExpiringUrgent = false;
        req.IsExpired = false;

        req.Source = string.Equals(confirmation.Source, "Manual", StringComparison.OrdinalIgnoreCase) ? "manual" : "import";
        req.SourceText = confirmation.StatusText;
        req.AsAtUtc = confirmation.AsAtUtc;
        req.ConfirmedBy = confirmation.ByName;

        var asAtDay = DateOnly.FromDateTime(confirmation.AsAtUtc);
        req.IsOutOfDate = today.DayNumber - asAtDay.DayNumber > staleDays;

        if (confirmation.ExpiryDate is { } expiry)
        {
            req.ExpiryDate = expiry.ToString("yyyy-MM-dd");
        }

        if (req.IsOutOfDate)
        {
            req.Status = "missing";
            return;
        }

        req.Status = confirmation.Status switch
        {
            Approved => "approved",
            Pending => "under_review",
            _ => "rejected"
        };

        if (req.Status == "approved" && confirmation.ExpiryDate is { } exp)
        {
            var diff = exp.DayNumber - today.DayNumber;
            req.DaysUntilExpiry = diff;
            req.IsExpired = diff < 0;
            req.IsExpiringUrgent = diff >= 0 && diff <= urgentDays;
            req.IsExpiring = diff >= 0 && diff <= warnDays;
        }
    }
}
