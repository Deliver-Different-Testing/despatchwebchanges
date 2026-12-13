#nullable enable
using System.Globalization;
using DespatchWeb.Models;

namespace DespatchWeb.Services.AgentCompliance;

// Same rule as the Configurator's ComplianceBadge. First match wins: out of date, expired, not approved,
// pending, expires soon, approved. A missing line with nothing confirmed gives no badge.
public static class ComplianceBadgeRule
{
    public static AgentComplianceBadge? From(AgentRequirementStatus? req)
    {
        if (req is null)
        {
            return null;
        }

        var (key, word, tone) = Classify(req);
        return key is null ? null : new AgentComplianceBadge(key, $"{req.DocumentTypeName}: {word}", tone!, DetailFor(req, word));
    }

    private static (string? Key, string Word, string? Tone) Classify(AgentRequirementStatus r)
    {
        if (r.IsOutOfDate)
        {
            return ("out_of_date", "out of date", "grey");
        }

        if (r.Status == "approved" && r.IsExpired)
        {
            return ("expired", "expired", "red");
        }

        return r.Status switch
        {
            "rejected" => ("not_approved", "not approved", "red"),
            "under_review" or "uploaded" => ("pending", "pending", "amber"),
            "approved" when r.IsExpiring => ("expires_soon", "expires soon", "amber"),
            "approved" => ("approved", "approved", "green"),
            _ => (null, string.Empty, null)
        };
    }

    private static string DetailFor(AgentRequirementStatus r, string word)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(r.SourceText))
        {
            parts.Add($"Source says \"{r.SourceText}\"");
        }

        if (r.AsAtUtc is { } asAt)
        {
            parts.Add($"as at {asAt.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(r.ExpiryDate))
        {
            parts.Add($"expires {r.ExpiryDate}");
        }

        if (!string.IsNullOrWhiteSpace(r.ConfirmedBy))
        {
            parts.Add($"entered by {r.ConfirmedBy}");
        }

        return parts.Count == 0 ? word : string.Join(", ", parts);
    }
}
