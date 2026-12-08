using DespatchWeb.Constants;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;

namespace DespatchWeb.Services;

internal static class StopLegDefaults
{
    /// <summary>
    /// Resets a freshly created leg to an undispatched, not-done state and links it to its parent,
    /// copying the booking details every child leg inherits.
    /// </summary>
    internal static void ApplyParentCarryOver(TucJob leg, TucJob parent, int parentId)
    {
        // A finished parent status does not carry over onto a leg created not-done.
        leg.UcjbStatus = JobStatusGroups.Completed.Contains(parent.UcjbStatus ?? (int)JobStatus.New)
            ? (int)JobStatus.New
            : parent.UcjbStatus;
        leg.UcjbCourierId = null;
        leg.UcjbJobDone = false;
        leg.UcjbOpId = parent.UcjbOpId;
        leg.UcjbDispId = null;
        leg.UcjbVan = parent.UcjbVan;
        leg.UcjbReturn = parent.UcjbReturn;
        leg.UcjbVoid = false;
        leg.UcjbAttention = true;
        leg.UcjbPickUpFrom = parent.UcjbPickUpFrom;
        leg.UcjbPaged = false;
        leg.UcjbClientCode = parent.UcjbClientCode;
        leg.UcjbRefJobId = parent.UcjbId;
        leg.UcjbDispDate = null;
        leg.UcjbDispTime = null;
        leg.SaturdayDelivery = false;
        leg.ClientNotes = parent.ClientNotes;
        leg.UcjbContactPhone = parent.UcjbContactPhone;
        leg.ContactId = parent.ContactId;
        leg.DeliverToPrivateBusiness = null;
        leg.DeliverToLeaveId = null;
        leg.ProofOfDelivery = null;
        leg.ProofOfDeliveryEmail = null;
        leg.ParentId = parentId;
    }
}