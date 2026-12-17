#nullable enable
using System.Collections.Concurrent;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Returns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Serilog;

namespace DespatchWeb.Services;

public sealed class ReturnJobService(
    IDbContextFactory<DespatchContext> contextFactory,
    IJobCommandRepository commandRepository,
    IJobQueryRepository queryRepository,
    IRateJobService rateJobService,
    ITenantInfoService infoService,
    ITenantClock clock,
    IMemoryCache cache) : IReturnJobService
{
    private static readonly TimeSpan IdempotencyWindow = TimeSpan.FromMinutes(10);

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> KeyLocks = new();

    public async Task<ReturnJobResult> BookReturnAsync(int outboundJobId, ReturnJobRequest request,
        CancellationToken ct = default)
    {
        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? null
            : $"return-job:{infoService.GetCurrentTenantId()}:{outboundJobId}:{request.IdempotencyKey}";
        if (idempotencyKey is null)
        {
            return await BookAsync(outboundJobId, request, ct);
        }

        var gate = KeyLocks.GetOrAdd(idempotencyKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (cache.TryGetValue(idempotencyKey, out ReturnJobResult? earlier) && earlier != null)
            {
                return earlier;
            }

            var result = await BookAsync(outboundJobId, request, ct);
            if (result.Success)
            {
                cache.Set(idempotencyKey, result, IdempotencyWindow);
            }

            return result;
        }
        finally
        {
            gate.Release();
            KeyLocks.TryRemove(new KeyValuePair<string, SemaphoreSlim>(idempotencyKey, gate));
        }
    }

    private async Task<ReturnJobResult> BookAsync(int outboundJobId, ReturnJobRequest request, CancellationToken ct)
    {
        var outbound = await LoadOutboundAsync(outboundJobId, ct);
        if (outbound is null)
        {
            return Refused("Job not found.", StatusCodes.Status404NotFound);
        }

        if (ReturnJobBuilder.Ineligible(outbound) is { } reason)
        {
            return Refused(reason, StatusCodes.Status409Conflict);
        }

        if (outbound.ClientId is null)
        {
            return Refused("The job has no account to book the return under.", StatusCodes.Status409Conflict);
        }

        if (await FindBlockingLinkAsync(outbound, ct) is { } blocked)
        {
            return Refused(blocked, StatusCodes.Status409Conflict);
        }

        if (request.ContactId is { } requestedContact
            && !await IsUsableContactAsync(outbound.ClientId.Value, requestedContact, ct))
        {
            return Refused("That contact does not belong to this account.", StatusCodes.Status422UnprocessableEntity);
        }

        var speedId = request.SpeedId ?? outbound.SpeedId;
        if (speedId is null or 0)
        {
            return Refused("Choose a service for the return.", StatusCodes.Status422UnprocessableEntity);
        }

        var contactUsable = await IsUsableContactAsync(outbound.ClientId.Value, outbound.ContactId, ct);
        var jobNumber = await commandRepository.GenerateJobNumberAsync(speedId.Value);
        var draft = ReturnJobBuilder.Build(outbound, request, jobNumber, clock.TenantNow, infoService.GetContactId(),
            contactUsable);

        var created = await commandRepository.CreateMinimalTucJobAsync(draft.Input, ct);
        if (!created.Success || created.JobId is not { } newJobId)
        {
            Log.Warning("Return of job {JobId} was not created: {Message}", outboundJobId, created.Message);
            return Refused(created.Message ?? "The return could not be created.", StatusCodes.Status422UnprocessableEntity);
        }

        var incomplete = new List<string>();
        await TryStepAsync("link and copy the parcels", incomplete, outboundJobId, newJobId,
            () => LinkAndCopyAsync(outbound, request, draft, newJobId, ct));
        var rateFailed = await RateAsync(newJobId);
        await TryStepAsync("write the job notes", incomplete, outboundJobId, newJobId,
            () => WriteNotesAsync(outbound, jobNumber, newJobId));

        decimal? amount = null;
        await TryStepAsync("read the price", incomplete, outboundJobId, newJobId,
            async () => amount = await ReadAmountAsync(newJobId, ct));

        var message = incomplete.Count == 0
            ? null
            : $"Return {jobNumber} was created but could not {string.Join(" or ", incomplete)}. Check it before dispatching.";
        return new ReturnJobResult(true, newJobId, jobNumber, amount, rateFailed, message);
    }

    private static ReturnJobResult Refused(string message, int statusCode) =>
        new(false, null, null, null, false, message, statusCode);

    private static async Task TryStepAsync(string description, List<string> incomplete, int outboundJobId, int newJobId,
        Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Return {NewJobId} of job {JobId}: could not {Step}", newJobId, outboundJobId, description);
            incomplete.Add(description);
        }
    }

    /// <summary>Why this job already has a return or split legs, so a second return is not booked by accident.</summary>
    private async Task<string?> FindBlockingLinkAsync(OutboundJob outbound, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var prefix = Helpers.ReturnLinks.OurRefPrefix;

        var live = await context.TucJobs.AsNoTracking()
            .Where(j => !j.UcjbVoid && j.InformationParentId == outbound.Id && j.UcjbOurRef != null && j.UcjbOurRef.StartsWith(prefix))
            .Select(j => j.UcjbNumber).FirstOrDefaultAsync(ct);
        var archived = live ?? await context.TucJobArchives.AsNoTracking()
            .Where(j => !j.UcjbVoid && j.InformationParentId == outbound.Id && j.UcjbOurRef != null && j.UcjbOurRef.StartsWith(prefix))
            .Select(j => j.UcjbNumber).FirstOrDefaultAsync(ct);
        if (archived is not null)
        {
            return $"A return ({archived}) is already booked for this job. Void it first to book another.";
        }

        var hasLegs = await context.TucJobs.AsNoTracking().AnyAsync(j => j.ParentId == outbound.Id, ct)
            || await context.TucJobArchives.AsNoTracking().AnyAsync(j => j.ParentId == outbound.Id, ct);
        return hasLegs ? "A job that has been split or has extra stops cannot be returned from here." : null;
    }

    public async Task<ReturnJobDraftView?> GetDraftAsync(int outboundJobId, CancellationToken ct = default)
    {
        var outbound = await LoadOutboundAsync(outboundJobId, ct);
        if (outbound is null)
        {
            return null;
        }

        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var items = await LoadOutboundItemsAsync(context, outbound, ct);
        var accountName = outbound.ClientId is { } clientId
            ? await context.TucClients.AsNoTracking().Where(c => c.UcclId == clientId).Select(c => c.UcclName)
                .FirstOrDefaultAsync(ct)
            : null;
        var contactUsable = outbound.ClientId is { } cid && await IsUsableContactAsync(cid, outbound.ContactId, ct);

        var depot = outbound.DepotId is { } depotId
            ? await context.TblBulkRegions.AsNoTracking().Where(d => d.BulkRegionId == depotId && d.Active)
                .Select(d => new {d.Name, d.AddressLine1, d.AddressLine2, d.AddressLine3, d.AddressLine4, d.AddressLine5,
                    d.AddressLine6, d.AddressLine7, d.AddressLine8, d.PickupLatitude, d.PickupLongitude})
                .FirstOrDefaultAsync(ct)
            : null;

        return new ReturnJobDraftView(
            outbound.Id,
            outbound.Number,
            outbound.ClientId,
            accountName,
            contactUsable ? outbound.ContactId : null,
            contactUsable ? outbound.BookedBy : null,
            outbound.Delivery,
            outbound.Pickup,
            outbound.SpeedId,
            outbound.VehicleSizeId,
            ReturnJobBuilder.SummariseParcels(items),
            outbound.RefA,
            outbound.RefB,
            depot?.Name,
            depot is null
                ? null
                : new AddressViewModel
                {
                    AddressLine1 = depot.AddressLine1, AddressLine2 = depot.AddressLine2, AddressLine3 = depot.AddressLine3,
                    AddressLine4 = depot.AddressLine4, AddressLine5 = depot.AddressLine5, AddressLine6 = depot.AddressLine6,
                    AddressLine7 = depot.AddressLine7, AddressLine8 = depot.AddressLine8,
                    Latitude = depot.PickupLatitude, Longitude = depot.PickupLongitude
                },
            ReturnJobBuilder.Ineligible(outbound));
    }

    private async Task<OutboundJob?> LoadOutboundAsync(int jobId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);

        var live = await context.TucJobs.AsNoTracking().Where(j => j.UcjbId == jobId).Select(j => new OutboundJob
        {
            Id = j.UcjbId,
            Number = j.UcjbNumber,
            Void = j.UcjbVoid,
            ClientId = j.UcjbClientId,
            ContactId = j.ContactId,
            BookedBy = j.UcjbContact,
            SpeedId = j.UcjbSpeed,
            VehicleSizeId = j.UcjbSize,
            TypeId = j.UcjbType,
            RefA = j.UcjbClientRefa,
            RefB = j.UcjbClientRefb,
            OurRef = j.UcjbOurRef,
            Pickup = new AddressViewModel
            {
                AddressLine1 = j.PickupAddressLine1, AddressLine2 = j.PickupAddressLine2,
                AddressLine3 = j.PickupAddressLine3, AddressLine4 = j.PickupAddressLine4,
                AddressLine5 = j.PickupAddressLine5, AddressLine6 = j.PickupAddressLine6,
                AddressLine7 = j.PickupAddressLine7, AddressLine8 = j.PickupAddressLine8,
                Latitude = j.PickUpLatitude, Longitude = j.PickUpLongitude
            },
            Delivery = new AddressViewModel
            {
                AddressLine1 = j.DeliveryAddressLine1, AddressLine2 = j.DeliveryAddressLine2,
                AddressLine3 = j.DeliveryAddressLine3, AddressLine4 = j.DeliveryAddressLine4,
                AddressLine5 = j.DeliveryAddressLine5, AddressLine6 = j.DeliveryAddressLine6,
                AddressLine7 = j.DeliveryAddressLine7, AddressLine8 = j.DeliveryAddressLine8,
                Latitude = j.DeliveryLatitude, Longitude = j.DeliveryLongitude
            },
            PickupContactName = j.PickupFromContact,
            PickupContactPhone = j.PickupFromPhone,
            DeliverToContactName = j.DeliverToContact,
            DeliverToContactPhone = j.DeliverToPhone,
            ParentId = j.ParentId,
            InformationParentId = j.InformationParentId,
            RouteId = j.RouteId,
            AgentId = j.AgentId,
            NationwideLegRole = j.NationwideLegRole,
            Cubic = (decimal?)j.Cubic,
            DgClass = j.Dgclass,
            DryIceWeight = j.DryIceWeight,
            AccessorialChargeGroupId = j.AccessorialChargeGroupId,
            PrivateRes = j.DeliverToPrivateBusiness == 1,
            Quantity = j.UcjbQty,
            Weight = j.UcjbWeight,
            DepotId = j.DepotId
        }).FirstOrDefaultAsync(ct);
        if (live != null)
        {
            return live;
        }

        return await context.TucJobArchives.AsNoTracking().Where(j => j.UcjbId == jobId).Select(j => new OutboundJob
        {
            Id = j.UcjbId,
            Number = j.UcjbNumber,
            IsArchived = true,
            Void = j.UcjbVoid,
            ClientId = j.UcjbClientId,
            ContactId = j.ContactId,
            BookedBy = j.UcjbContact,
            SpeedId = j.UcjbSpeed,
            VehicleSizeId = j.UcjbSize,
            TypeId = j.UcjbType,
            RefA = j.UcjbClientRefa,
            RefB = j.UcjbClientRefb,
            OurRef = j.UcjbOurRef,
            Pickup = new AddressViewModel
            {
                AddressLine1 = j.PickupAddressLine1, AddressLine2 = j.PickupAddressLine2,
                AddressLine3 = j.PickupAddressLine3, AddressLine4 = j.PickupAddressLine4,
                AddressLine5 = j.PickupAddressLine5, AddressLine6 = j.PickupAddressLine6,
                AddressLine7 = j.PickupAddressLine7, AddressLine8 = j.PickupAddressLine8,
                Latitude = j.PickUpLatitude, Longitude = j.PickUpLongitude
            },
            Delivery = new AddressViewModel
            {
                AddressLine1 = j.DeliveryAddressLine1, AddressLine2 = j.DeliveryAddressLine2,
                AddressLine3 = j.DeliveryAddressLine3, AddressLine4 = j.DeliveryAddressLine4,
                AddressLine5 = j.DeliveryAddressLine5, AddressLine6 = j.DeliveryAddressLine6,
                AddressLine7 = j.DeliveryAddressLine7, AddressLine8 = j.DeliveryAddressLine8,
                Latitude = j.DeliveryLatitude, Longitude = j.DeliveryLongitude
            },
            DeliverToContactName = j.DeliverToContact,
            DeliverToContactPhone = j.DeliverToPhone,
            ParentId = j.ParentId,
            InformationParentId = j.InformationParentId,
            RouteId = j.RouteId,
            AgentId = j.AgentId,
            NationwideLegRole = j.NationwideLegRole,
            Cubic = (decimal?)j.Cubic,
            DgClass = j.Dgclass,
            DryIceWeight = j.DryIceWeight,
            AccessorialChargeGroupId = j.AccessorialChargeGroupId,
            PrivateRes = j.DeliverToPrivateBusiness == 1,
            Quantity = j.UcjbQty,
            Weight = j.UcjbWeight,
            DepotId = j.DepotId
        }).FirstOrDefaultAsync(ct);
    }

    private async Task<bool> IsUsableContactAsync(int clientId, int? contactId, CancellationToken ct)
    {
        if (contactId is not { } id)
        {
            return false;
        }

        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.TucClientContacts.AsNoTracking().AnyAsync(c => c.UcctId == id && c.Active
            && (c.UcctClientId == clientId
                || context.TblClientContacts.Any(cc => cc.ContactId == id && cc.ClientId == clientId)), ct);
    }

    private async Task LinkAndCopyAsync(OutboundJob outbound, ReturnJobRequest request, ReturnJobDraft draft, int newJobId,
        CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);

        var job = await context.TucJobs.AsTracking().FirstAsync(j => j.UcjbId == newJobId, ct);
        job.InformationParentId = draft.InformationParentId;
        job.UcjbQty = outbound.Quantity ?? job.UcjbQty;
        job.UcjbWeight = outbound.Weight ?? job.UcjbWeight;
        if (request.RefA is not null && string.IsNullOrWhiteSpace(request.RefA))
        {
            job.UcjbClientRefa = null;
        }

        if (request.RefB is not null && string.IsNullOrWhiteSpace(request.RefB))
        {
            job.UcjbClientRefb = null;
        }

        if (draft.ContactId is { } contactId)
        {
            job.ContactId = contactId;
            var name = await context.TucClientContacts.AsNoTracking().Where(c => c.UcctId == contactId)
                .Select(c => c.UcctFirstname + " " + c.UcctSurname).FirstOrDefaultAsync(ct);
            if (!string.IsNullOrWhiteSpace(name))
            {
                job.UcjbContact = name;
            }
        }

        var items = await LoadOutboundItemsAsync(context, outbound, ct);
        if (items.Count > 0)
        {
            var (lines, types) = ReturnJobBuilder.BuildLines(items, newJobId);
            context.TucJobItems.AddRange(lines);
            context.TucJobItemTypes.AddRange(types);
        }

        await context.SaveChangesAsync(ct);
    }

    private static async Task<List<OutboundItem>> LoadOutboundItemsAsync(DespatchContext context, OutboundJob outbound,
        CancellationToken ct)
    {
        if (outbound.IsArchived)
        {
            var archived = await context.TucJobItemsArchives.AsNoTracking()
                .Where(i => i.JobId == outbound.Id && i.ChildJobId == null && (i.ItemStatus ?? 0) == 0)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.ItemId).ToListAsync(ct);
            var archivedTypes = await context.TucJobItemTypesArchives.AsNoTracking()
                .Where(t => t.JobId == outbound.Id).ToListAsync(ct);
            return archived.Select(i => new OutboundItem(i.Items, i.Weight, i.Length, i.Height, i.Depth, i.Pu, i.Do,
                i.Dgclass, i.Notes, i.PrivateRes, i.Cubic,
                archivedTypes.Where(t => t.ItemId == i.ItemId).Select(t => new OutboundItemType(t.ItemTypeId, t.Quantity))
                    .ToList())).ToList();
        }

        var live = await context.TucJobItems.AsNoTracking()
            .Where(i => i.JobId == outbound.Id && i.ChildJobId == null && (i.ItemStatus ?? 0) == 0)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.ItemId).ToListAsync(ct);
        if (live.Count > 0)
        {
            var liveTypes = await context.TucJobItemTypes.AsNoTracking().Where(t => t.JobId == outbound.Id)
                .ToListAsync(ct);
            return live.Select(i => new OutboundItem(i.Items, i.Weight, i.Length, i.Height, i.Depth, i.Pu, i.Do,
                i.Dgclass, i.Notes, i.PrivateRes, i.Cubic,
                liveTypes.Where(t => t.ItemId == i.ItemId).Select(t => new OutboundItemType(t.ItemTypeId, t.Quantity))
                    .ToList())).ToList();
        }

        // A bulk-imported job can still hold its lines in the bulk tables.
        var bulkParentId = await context.TucJobs.AsNoTracking().Where(j => j.UcjbId == outbound.Id)
            .Select(j => j.BulkParentId).FirstOrDefaultAsync(ct);
        if (bulkParentId is not { } bulkId)
        {
            return [];
        }

        var bulk = await context.TblBulkJobItems.AsNoTracking().Where(i => i.JobId == bulkId && i.ChildJobId == null)
            .OrderBy(i => i.ItemId).ToListAsync(ct);
        var bulkTypes = await context.TblBulkJobItemTypes.AsNoTracking().Where(t => t.JobId == bulkId).ToListAsync(ct);
        return bulk.Select(i => new OutboundItem(i.Items, i.Weight, i.Length, i.Height, i.Depth, i.Pu, i.Do,
            i.Dgclass, i.Notes, i.PrivateRes, i.Cubic,
            bulkTypes.Where(t => t.ItemId == i.ItemId).Select(t => new OutboundItemType(t.ItemTypeId, t.Quantity))
                .ToList())).ToList();
    }

    /// <summary>Same rate step as an address or service edit; a rating failure leaves the job to be repriced.</summary>
    private async Task<bool> RateAsync(int jobId)
    {
        try
        {
            if (infoService.UsesUsRating())
            {
                var details = await queryRepository.GetJobDetailsForRatingAsync(jobId);
                if (!details.IsManuallyRated)
                {
                    await rateJobService.RateJobUsAsync(details);
                }
            }
            else
            {
                var details = await queryRepository.GetJobDetailsForRatingNzAsync(jobId, false);
                if (!details.IsManuallyRated)
                {
                    await rateJobService.RateJobNzAsync(details);
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Return job {JobId} was created but could not be rated", jobId);
            return true;
        }
    }

    private async Task WriteNotesAsync(OutboundJob outbound, string returnNumber, int newJobId)
    {
        var staffId = infoService.GetStaffId();
        var now = clock.TenantNow;
        var user = await queryRepository.GetStaffNameAsync(staffId) ?? "dispatch";
        if (!outbound.IsArchived)
        {
            await commandRepository.AddEntityAsync(Note(outbound.Id, $"Return booked: {returnNumber} by {user}", staffId, now));
        }

        await commandRepository.AddEntityAsync(Note(newJobId, ReturnJobBuilder.OurRefFor(outbound.Number), staffId, now));
        await commandRepository.SaveChangesAsync();
    }

    private TucNote Note(int jobId, string text, int staffId, DateTime now) => new()
    {
        JobId = jobId,
        NoteText = text,
        CreatedBy = staffId,
        CreatedDate = now,
        CreatedDateUtc = clock.UtcNow,
        NoteTypeId = (int)NoteType.InternalNote,
        UpdatedBy = staffId,
        UpdatedDate = now,
        UpdatedDateUtc = clock.UtcNow
    };

    private async Task<decimal?> ReadAmountAsync(int jobId, CancellationToken ct)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        return await context.TucJobs.AsNoTracking().Where(j => j.UcjbId == jobId).Select(j => j.UcjbAmount)
            .FirstOrDefaultAsync(ct);
    }
}
