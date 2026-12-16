#nullable enable
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Models;
using DespatchWeb.Models.Returns;

namespace DespatchWeb.Services;

/// <summary>
/// Builds a return-to-sender job from its outbound: addresses swapped (stored positions kept, never re-geocoded),
/// the outbound's booking contact, service, vehicle, references and parcels. The price is not set here; the new job is
/// rated by the normal rating engine once it exists.
/// </summary>
public static class ReturnJobBuilder
{
    private const string ReturnOfPrefix = Helpers.ReturnLinks.OurRefPrefix;

    /// <summary>Why this job cannot be returned, or null when it can.</summary>
    public static string? Ineligible(OutboundJob job)
    {
        if (job.Void)
        {
            return "A void job cannot be returned.";
        }

        if (IsReturn(job))
        {
            return "This job is already a return.";
        }

        if (job.ParentId.HasValue)
        {
            return "A leg of a split or multi-stop job cannot be returned on its own.";
        }

        if (job.RouteId.HasValue)
        {
            return "A routed job cannot be returned from here.";
        }

        if (job.AgentId.HasValue || job.NationwideLegRole.HasValue)
        {
            return "An agent leg cannot be returned from here.";
        }

        return null;
    }

    public static bool IsReturn(OutboundJob job) =>
        job.InformationParentId.HasValue
        && job.OurRef?.StartsWith(ReturnOfPrefix, StringComparison.Ordinal) == true;

    public static string OurRefFor(string outboundNumber) => ReturnOfPrefix + outboundNumber;

    public static ReturnJobDraft Build(
        OutboundJob outbound,
        ReturnJobRequest request,
        string jobNumber,
        DateTime tenantNow,
        int loggedInContactId,
        bool outboundContactUsable)
    {
        var ourRef = OurRefFor(outbound.Number);
        var contactId = request.ContactId ?? (outboundContactUsable ? outbound.ContactId : null);
        var from = request.From ?? outbound.Delivery;
        var to = request.To ?? outbound.Pickup;
        var fromIsOutboundDelivery = request.From is null;
        var toIsOutboundPickup = request.To is null;

        var input = new CreateMinimalTucJobInputModel
        {
            JobNumber = jobNumber,
            ClientId = outbound.ClientId ?? 0,
            SpeedId = request.SpeedId ?? outbound.SpeedId ?? 0,
            VehicleSizeId = request.VehicleSizeId ?? outbound.VehicleSizeId,
            Amount = 0m,
            FromAddress = from,
            ToAddress = to,
            PickUpLatitude = from.Latitude,
            PickUpLongitude = from.Longitude,
            DeliveryLatitude = to.Latitude,
            DeliveryLongitude = to.Longitude,
            FromContactName = fromIsOutboundDelivery ? outbound.DeliverToContactName : null,
            FromPhoneNumber = fromIsOutboundDelivery ? outbound.DeliverToContactPhone : null,
            ToContactName = toIsOutboundPickup ? outbound.PickupContactName : null,
            ToPhoneNumber = toIsOutboundPickup ? outbound.PickupContactPhone : null,
            Reference = request.RefA is null ? outbound.RefA : NullIfBlank(request.RefA),
            ReferenceB = request.RefB is null ? outbound.RefB : NullIfBlank(request.RefB),
            OurRef = ourRef,
            BookedBy = ResolveBookedBy(outbound),
            Type = TypeName(outbound.TypeId),
            Cubic = outbound.Cubic,
            DgClass = outbound.DgClass,
            DryIceWeight = outbound.DryIceWeight,
            AccessorialChargeGroupId = outbound.AccessorialChargeGroupId,
            FuelSurchargeAmount = 0,
            Pickup = request.ReadyTime ?? tenantNow,
            TenantCurrentTime = tenantNow,
            LoggedInContactId = loggedInContactId
        };

        return new ReturnJobDraft(input, contactId, outbound.Id, ourRef);
    }

    /// <summary>The outbound's parcel lines copied as they stand: no barcodes, fresh sequential item ids.</summary>
    public static (List<TucJobItem> Lines, List<TucJobItemType> Types) BuildLines(
        IEnumerable<OutboundItem> items, int jobId)
    {
        var lines = new List<TucJobItem>();
        var types = new List<TucJobItemType>();
        var itemId = 1;
        foreach (var item in items)
        {
            lines.Add(new TucJobItem
            {
                JobId = jobId,
                ItemId = itemId,
                Items = item.Items,
                Weight = item.Weight,
                Length = item.Length,
                Height = item.Height,
                Depth = item.Depth,
                Pu = item.Pu,
                Do = item.Do,
                Dgclass = item.DgClass,
                Notes = item.Notes,
                Cubic = item.Cubic,
                Barcode = null,
                ItemStatus = (byte)JobItemStatus.Active,
                SortOrder = itemId
            });
            types.AddRange(item.ItemTypes.Select(t => new TucJobItemType
            {
                JobId = jobId,
                ItemId = itemId,
                ItemTypeId = t.ItemTypeId,
                Quantity = t.Quantity
            }));
            itemId++;
        }

        return (lines, types);
    }

    /// <summary>"3 x Satchel A4, 1 x Box 10kg": the parcels the return will carry.</summary>
    public static string SummariseParcels(IEnumerable<OutboundItem> items)
    {
        var parts = items
            .GroupBy(i => string.IsNullOrWhiteSpace(i.Notes) ? "Parcel" : i.Notes.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Sum(i => i.Items)} x {g.Key}")
            .ToList();
        return parts.Count == 0 ? "No parcels recorded" : string.Join(", ", parts);
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string ResolveBookedBy(OutboundJob outbound) =>
        string.IsNullOrWhiteSpace(outbound.BookedBy) ? "Return to sender" : outbound.BookedBy;

    private static string? TypeName(double? typeId) => typeId switch
    {
        2 => "DELIVERTO",
        3 => "THIRDPARTY",
        1 => "PICKUP",
        _ => null
    };
}
