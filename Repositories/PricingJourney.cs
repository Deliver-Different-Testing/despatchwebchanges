using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Helpers;
using DespatchWeb.Models.RequestModels;

namespace DespatchWeb.Repositories;

internal static class PricingJourney
{
    public const string ReasonFieldName = "PricingChangeReason";

    public static void Stage(DespatchContext context, int? staffId, int jobId, bool archived, string fieldName,
        string oldValue, string newValue, string reason)
    {
        var updatedByType = DeliveryJourneyUpdatedBy.TypeForStaffId(staffId);
        var changeType = nameof(DeliveryJourneyChangeType.JobUpdate);
        var comments = PricingReason.Normalize(reason);

        if (archived)
        {
            context.JobDeliveryJourneyArchives.Add(new JobDeliveryJourneyArchive
            {
                JobId = jobId, ChangeType = changeType, FieldName = fieldName, OldValue = oldValue,
                NewValue = newValue, Comments = comments, StaffId = staffId,
                UpdatedAt = DateTime.UtcNow, UpdatedByType = updatedByType
            });
            return;
        }

        context.JobDeliveryJourneys.Add(new JobDeliveryJourney
        {
            JobId = jobId, ChangeType = changeType, FieldName = fieldName, OldValue = oldValue,
            NewValue = newValue, Comments = comments, StaffId = staffId,
            UpdatedAt = DateTime.UtcNow, UpdatedByType = updatedByType
        });
    }

    public static void StagePrebook(DespatchContext context, int? staffId, int prebookJobId, string fieldName,
        string oldValue, string newValue, string reason) =>
        context.PrebookPricingReasons.Add(new PrebookPricingReason
        {
            PrebookJobId = prebookJobId, FieldName = fieldName, OldValue = oldValue, NewValue = newValue,
            Reason = PricingReason.Normalize(reason), StaffId = staffId, CreatedUtc = DateTime.UtcNow
        });

    public static string FormatAmount(decimal? amount) =>
        (amount ?? 0m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}