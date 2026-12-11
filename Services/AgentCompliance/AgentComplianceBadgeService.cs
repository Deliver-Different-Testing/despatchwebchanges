#nullable enable
using System.Globalization;
using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Services.AgentCompliance;

// Mirrors the Configurator's NpAgentComplianceService.GetBadgesAsync: the picker must show the same
// badge the Agents list shows. Uploads first, then an imported or manual confirmation laid over them.
public sealed class AgentComplianceBadgeService(
    IDbContextFactory<DespatchContext> contextFactory,
    TimeProvider? timeProvider = null) : IAgentComplianceBadgeService
{
    public const string BadgeDocumentTypeIdKey = "Agents.BadgeDocumentTypeId";
    public const string StaleDaysKey = "Agents.ConfirmationStaleDays";

    private const int ExpiryWarningDaysFallback = 30;
    private const int ExpiryUrgentDaysFallback = 7;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyDictionary<int, AgentComplianceBadge>> GetBadgesAsync(
        IReadOnlyCollection<int> agentIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, AgentComplianceBadge>();
        if (agentIds.Count == 0)
        {
            return result;
        }

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var settings = await context.TenantSettings.AsNoTracking()
            .Where(s => s.SettingKey == BadgeDocumentTypeIdKey || s.SettingKey == StaleDaysKey)
            .ToDictionaryAsync(s => s.SettingKey, s => s.SettingValue, cancellationToken);

        var typeId = ParseBadgeDocumentTypeId(settings.GetValueOrDefault(BadgeDocumentTypeIdKey));
        if (typeId is null)
        {
            return result;
        }

        var type = await context.DocumentTypes.AsNoTracking()
            .Where(d => d.Id == typeId.Value && d.IsActive)
            .Select(d => new { d.Name, d.ExpiryWarningDays, d.ExpiryUrgentDays })
            .FirstOrDefaultAsync(cancellationToken);
        if (type is null)
        {
            return result;
        }

        var uploads = await LoadLatestUploadsAsync(context, typeId.Value, agentIds, cancellationToken);
        var confirmations = await LoadConfirmationsAsync(context, typeId.Value, agentIds, cancellationToken);
        var staleDays = ParseStaleDays(settings.GetValueOrDefault(StaleDaysKey));
        var warn = type.ExpiryWarningDays > 0 ? type.ExpiryWarningDays : ExpiryWarningDaysFallback;
        var urgent = type.ExpiryUrgentDays > 0 ? type.ExpiryUrgentDays : ExpiryUrgentDaysFallback;
        var today = DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime.Date);

        foreach (var id in agentIds.Distinct())
        {
            var req = uploads.TryGetValue(id, out var upload)
                ? FromUpload(type.Name, upload, warn, urgent, today)
                : new AgentRequirementStatus { DocumentTypeName = type.Name };
            if (confirmations.TryGetValue(id, out var confirmation))
            {
                AgentConfirmationOverlay.Apply(req, warn, urgent, confirmation, today, staleDays);
            }

            if (ComplianceBadgeRule.From(req) is { } badge)
            {
                result[id] = badge;
            }
        }

        return result;
    }

    public static int? ParseBadgeDocumentTypeId(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    public static int ParseStaleDays(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) && d is >= 1 and <= 365
            ? d
            : AgentConfirmationOverlay.DefaultStaleDays;

    private sealed record UploadSnapshot(string VerifyStatus, DateTime? ExpiryDate);

    private static AgentRequirementStatus FromUpload(string typeName, UploadSnapshot upload, int warn, int urgent, DateOnly today)
    {
        var req = new AgentRequirementStatus
        {
            DocumentTypeName = typeName,
            Status = upload.VerifyStatus switch
            {
                "Verified" => "approved",
                "Rejected" => "rejected",
                _ => "under_review"
            },
            Source = "upload"
        };

        if (upload.ExpiryDate is { } expiry)
        {
            var exp = DateOnly.FromDateTime(expiry);
            var diff = exp.DayNumber - today.DayNumber;
            req.ExpiryDate = exp.ToString("yyyy-MM-dd");
            req.DaysUntilExpiry = diff;
            if (req.Status == "approved")
            {
                req.IsExpired = diff < 0;
                req.IsExpiringUrgent = diff >= 0 && diff <= urgent;
                req.IsExpiring = diff >= 0 && diff <= warn;
            }
        }

        return req;
    }

    private static async Task<Dictionary<int, UploadSnapshot>> LoadLatestUploadsAsync(
        DespatchContext context, int typeId, IReadOnlyCollection<int> agentIds, CancellationToken ct)
    {
        var rows = await context.TucAgentDocuments.AsNoTracking()
            .Where(d => d.IsActive && d.DocumentTypeId == typeId && agentIds.Contains(d.AgentId))
            .Select(d => new { d.AgentId, d.VerifyStatus, d.ExpiryDate, d.UploadedDate })
            .ToListAsync(ct);

        return rows.GroupBy(r => r.AgentId).ToDictionary(
            g => g.Key,
            g =>
            {
                var latest = g.OrderByDescending(r => r.UploadedDate).First();
                return new UploadSnapshot(latest.VerifyStatus, latest.ExpiryDate);
            });
    }

    private static async Task<Dictionary<int, AgentConfirmationSnapshot>> LoadConfirmationsAsync(
        DespatchContext context, int typeId, IReadOnlyCollection<int> agentIds, CancellationToken ct)
    {
        var rows = await context.TucAgentRequirementConfirmations.AsNoTracking()
            .Where(c => c.IsActive && c.DocumentTypeId == typeId && agentIds.Contains(c.AgentId))
            .Select(c => new { c.AgentId, c.Status, c.StatusText, c.ExpiryDate, c.AsAtUtc, c.Source, c.ByContactId })
            .ToListAsync(ct);

        var contactIds = rows.Where(r => r.ByContactId != null).Select(r => r.ByContactId!.Value).Distinct().ToList();
        var names = contactIds.Count == 0
            ? []
            : (await context.TucClientContacts.AsNoTracking()
                .Where(c => contactIds.Contains(c.UcctId))
                .Select(c => new { c.UcctId, c.UcctFirstname, c.UcctSurname })
                .ToListAsync(ct))
            .ToDictionary(c => c.UcctId, c => $"{c.UcctFirstname} {c.UcctSurname}".Trim());

        return rows.GroupBy(r => r.AgentId).ToDictionary(
            g => g.Key,
            g =>
            {
                var r = g.First();
                return new AgentConfirmationSnapshot(
                    r.Status, r.StatusText, r.ExpiryDate is { } d ? DateOnly.FromDateTime(d) : null, r.AsAtUtc, r.Source,
                    r.ByContactId is { } id && names.TryGetValue(id, out var name) && name.Length > 0 ? name : null);
            });
    }
}
