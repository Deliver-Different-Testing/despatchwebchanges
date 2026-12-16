using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.Returns;
using DespatchWeb.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DespatchWeb.Tests.Services;

public class ReturnJobServiceTests : IAsyncDisposable
{
    private const int ClientId = 10;
    private const int OutboundId = 500;
    private const int ContactId = 33;

    private readonly SqliteTestDatabase _db = new();
    private readonly DespatchContext _seed;
    private readonly IDbContextFactory<DespatchContext> _factory;
    private readonly IJobCommandRepository _commands = Substitute.For<IJobCommandRepository>();
    private readonly IJobQueryRepository _queries = Substitute.For<IJobQueryRepository>();
    private readonly IRateJobService _rating = Substitute.For<IRateJobService>();
    private readonly ITenantInfoService _info = Substitute.For<ITenantInfoService>();
    private readonly IMemoryCache _cache = new MemoryCache(new MemoryCacheOptions());
    private readonly List<object> _added = [];
    private int _numbers = 500;

    public ReturnJobServiceTests()
    {
        _seed = _db.CreateContext();
        _factory = _db.CreateFactoryMock();
        using (var cmd = _db.Connection.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE IF NOT EXISTS tblReference (ucrfID INTEGER, ucrfClientID INTEGER, ucrfName TEXT, Grouping TEXT, ReferenceID INTEGER, ClientID INTEGER, Name TEXT);";
            cmd.ExecuteNonQuery();
        }

        SeedBase();

        var createJob = new CreateJobService(_factory);
        _commands.GenerateJobNumberAsync(Arg.Any<int>()).Returns(_ => $"E{++_numbers}");
        _commands.CreateMinimalTucJobAsync(Arg.Any<CreateMinimalTucJobInputModel>(), Arg.Any<CancellationToken>())
            .Returns(call => createJob.CreateJobAsync(call.Arg<CreateMinimalTucJobInputModel>(), call.Arg<CancellationToken>()));
        _commands.AddEntityAsync(Arg.Any<TucNote>()).Returns(call =>
        {
            _added.Add(call.Arg<TucNote>());
            return Task.CompletedTask;
        });
        _info.GetStaffId().Returns(7);
        _info.GetContactId().Returns(91);
        _info.GetCurrentTenantId().Returns("t1");
        _info.UsesUsRating().Returns(true);
        _queries.GetStaffNameAsync(7).Returns("Dee Dispatcher");
        _queries.GetJobDetailsForRatingAsync(Arg.Any<int>()).Returns(new JobRatingDetailsDto());
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _seed.DisposeAsync();
        await _db.DisposeAsync();
    }

    private ReturnJobService Sut() => new(_factory, _commands, _queries, _rating, _info,
        new Helpers.FakeTenantClock(new DateTime(2026, 12, 16, 10, 30, 0)), _cache);

    private void SeedBase()
    {
        _seed.TucClients.Add(new TucClient
        {
            UcclId = ClientId, UcclName = "Crisis Client", UcclLegalName = "Crisis Client Ltd", Smsname = "CRISIS",
            UcclCode = "CRISIS", UcclGroupId = 5, UcclBillingType = 1, UcclActive = true, UcclAverageDailyGroup = 1,
            SiteId = 1, StartingWeightExcess = 0, AlertLatePickUp = 0, AlertLateDelivery = 0, InternetRebate = 0,
            ReferenceAmandatory = false, ReferenceAdefineList = false, ReferenceBmandatory = false,
            ReferenceBdefineList = false, Created = TestDates.Now, CreatedBy = "t", LastModified = TestDates.Now,
            LastModifiedBy = "t"
        });
        _seed.TucJobTypeGroupings.Add(new TucJobTypeGrouping {GroupingId = 1, GroupingName = "Default", RatingEnabled = false});
        _seed.TucJobTypes.Add(new TucJobType
        {
            UcjtId = 4, UcjtName = "Standard", SystemName = "Standard", WebServiceEntry = true, UcjtBaseRate = 0,
            UcjtUnitRate = 0, GroupingId = 1, ShowPhotosWhenChild = true, Created = TestDates.Now, CreatedBy = "t",
            LastModified = TestDates.Now, LastModifiedBy = "t"
        });
        _seed.TblSettings.Add(TestSettings.Minimal());
        _seed.TucClientContacts.Add(new TucClientContact
        {
            UcctId = ContactId, UcctClientId = ClientId, UcctFirstname = "Pat", UcctSurname = "Booker", Active = true,
            Created = TestDates.Now, CreatedBy = "t", LastModified = TestDates.Now, LastModifiedBy = "t"
        });
        _seed.TucJobs.Add(Outbound());
        _seed.TucJobItems.Add(new TucJobItem {JobId = OutboundId, ItemId = 1, Items = 3, Weight = 1.5, Length = 30, Height = 5, Depth = 22, Notes = "Satchel A4", Barcode = "BC1", ItemStatus = 0, SortOrder = 1});
        _seed.TucJobItems.Add(new TucJobItem {JobId = OutboundId, ItemId = 2, Items = 1, Weight = 10, Length = 40, Height = 40, Depth = 40, Notes = "Box 10kg", ItemStatus = 0, SortOrder = 2});
        _seed.SaveChanges();
    }

    private static TucJob Outbound(Action<TucJob>? tweak = null)
    {
        var job = new TucJob
        {
            UcjbId = OutboundId, UcjbNumber = "E500", UcjbDate = TestDates.Today, UcjbClientId = ClientId,
            ContactId = ContactId, UcjbContact = "Pat Booker", UcjbSpeed = 4, UcjbSize = 2, UcjbClientRefa = "INV-1",
            UcjbClientRefb = "PO-9", PickupAddressLine1 = "Sender Pty", PickupAddressLine3 = "1 Sender St",
            PickupAddressLine5 = "Melbourne", PickUpLatitude = -37.8m, PickUpLongitude = 144.9m,
            DeliveryAddressLine1 = "Receiver Pty", DeliveryAddressLine3 = "2 Receiver Rd", DeliveryAddressLine5 = "Geelong",
            DeliveryLatitude = -38.1m, DeliveryLongitude = 144.3m, PickupFromContact = "Sam Sender",
            PickupFromPhone = "0400 000 001", DeliverToContact = "Rae Receiver", DeliverToPhone = "0400 000 002"
        };
        tweak?.Invoke(job);
        return job;
    }

    private async Task SetOutboundAsync(Action<TucJob> tweak)
    {
        var job = await _seed.TucJobs.AsTracking().FirstAsync(j => j.UcjbId == OutboundId, TestContext.Current.CancellationToken);
        tweak(job);
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<TucJob> LoadJobAsync(int id)
    {
        await using var ctx = _db.CreateContext();
        return await ctx.TucJobs.AsNoTracking().FirstAsync(j => j.UcjbId == id, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task BookReturn_CreatesALinkedJobWithSwappedAddressesContactAndReferences()
    {
        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        var job = await LoadJobAsync(result.JobId!.Value);
        Assert.Equal("Receiver Pty", job.PickupAddressLine1);
        Assert.Equal("Sender Pty", job.DeliveryAddressLine1);
        Assert.Equal(-38.1m, job.PickUpLatitude);
        Assert.Equal(144.9m, job.DeliveryLongitude);
        Assert.Equal(ContactId, job.ContactId);
        Assert.Equal("Pat Booker", job.UcjbContact);
        Assert.Equal("INV-1", job.UcjbClientRefa);
        Assert.Equal("PO-9", job.UcjbClientRefb);
        Assert.Equal("Return of E500", job.UcjbOurRef);
        Assert.Equal(OutboundId, job.InformationParentId);
        Assert.Null(job.ParentId);
        Assert.False(job.UcjbReturn);
        Assert.Equal(4, job.UcjbSpeed);
        Assert.Equal(2, job.UcjbSize);
    }

    [Fact]
    public async Task BookReturn_CopiesTheParcelsLineForLineWithoutBarcodes()
    {
        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        await using var ctx = _db.CreateContext();
        var lines = await ctx.TucJobItems.AsNoTracking().Where(i => i.JobId == result.JobId)
            .OrderBy(i => i.ItemId).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["Satchel A4", "Box 10kg"], lines.Select(l => l.Notes));
        Assert.Equal([3, 1], lines.Select(l => l.Items));
        Assert.All(lines, l => Assert.Null(l.Barcode));
    }

    [Fact]
    public async Task BookReturn_LeavesTheOutboundUntouched()
    {
        var before = await LoadJobAsync(OutboundId);

        await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        var after = await LoadJobAsync(OutboundId);
        Assert.Equal(before.UcjbAmount, after.UcjbAmount);
        Assert.Equal(before.CourierPayment, after.CourierPayment);
        Assert.Null(after.InformationParentId);
        await using var ctx = _db.CreateContext();
        Assert.Equal(2, await ctx.TucJobItems.CountAsync(i => i.JobId == OutboundId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BookReturn_RatesTheNewJobWithTheNormalEngine()
    {
        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.False(result.RateFailed);
        await _queries.Received(1).GetJobDetailsForRatingAsync(result.JobId!.Value);
        await _rating.Received(1).RateJobUsAsync(Arg.Any<JobRatingDetailsDto>());
    }

    [Fact]
    public async Task BookReturn_UsesTheNzEngineOnNzTenants()
    {
        _info.UsesUsRating().Returns(false);
        _queries.GetJobDetailsForRatingNzAsync(Arg.Any<int>(), false).Returns(new JobRatingDetailsDtoNz());

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.False(result.RateFailed);
        await _rating.Received(1).RateJobNzAsync(Arg.Any<JobRatingDetailsDtoNz>());
        await _rating.DidNotReceive().RateJobUsAsync(Arg.Any<JobRatingDetailsDto>());
    }

    [Fact]
    public async Task BookReturn_KeepsTheJobAndFlagsWhenRatingFails()
    {
        _rating.RateJobUsAsync(Arg.Any<JobRatingDetailsDto>()).ThrowsAsync(new InvalidOperationException("no rate card"));

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.True(result.RateFailed);
        Assert.NotNull(await LoadJobAsync(result.JobId!.Value));
    }

    [Fact]
    public async Task BookReturn_WritesANoteOnBothJobs()
    {
        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        var notes = _added.OfType<TucNote>().ToList();
        Assert.Contains(notes, n => n.JobId == OutboundId && n.NoteText == $"Return booked: {result.JobNumber} by Dee Dispatcher");
        Assert.Contains(notes, n => n.JobId == result.JobId && n.NoteText == "Return of E500");
        await _commands.Received().SaveChangesAsync();
    }

    [Fact]
    public async Task BookReturn_FallsBackToTheAccountDefaultWhenTheOutboundContactIsInactive()
    {
        _seed.TucClientContacts.Single(c => c.UcctId == ContactId).Active = false;
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.NotEqual(ContactId, (await LoadJobAsync(result.JobId!.Value)).ContactId);
    }

    [Fact]
    public async Task BookReturn_AppliesTheDispatchersOverrides()
    {
        var request = new ReturnJobRequest {RefA = "NEW", ContactId = ContactId, ReadyTime = new DateTime(2026, 12, 17, 8, 0, 0)};

        var result = await Sut().BookReturnAsync(OutboundId, request, TestContext.Current.CancellationToken);

        var job = await LoadJobAsync(result.JobId!.Value);
        Assert.Equal("NEW", job.UcjbClientRefa);
        Assert.Equal(new DateTime(2026, 12, 17, 8, 0, 0), job.UcjbTime);
    }

    [Fact]
    public async Task BookReturn_RefusesAContactFromAnotherAccount()
    {
        _seed.TucClientContacts.Add(new TucClientContact
        {
            UcctId = 777, UcctClientId = ClientId + 1, UcctFirstname = "Other", UcctSurname = "Account", Active = true,
            Created = TestDates.Now, CreatedBy = "t", LastModified = TestDates.Now, LastModifiedBy = "t"
        });
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest {ContactId = 777}, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(422, result.StatusCode);
    }

    [Fact]
    public async Task BookReturn_CopiesTheHeaderQuantityAndWeight()
    {
        await SetOutboundAsync(j => { j.UcjbQty = 4; j.UcjbWeight = 11.5; });

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        var job = await LoadJobAsync(result.JobId!.Value);
        Assert.Equal((short)4, job.UcjbQty);
        Assert.Equal(11.5, job.UcjbWeight);
    }

    [Fact]
    public async Task BookReturn_RefusesASecondReturnForTheSameJob()
    {
        var first = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        var second = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Equal(409, second.StatusCode);
        Assert.Contains(first.JobNumber!, second.Message);
    }

    [Fact]
    public async Task BookReturn_RefusesAJobThatHasSplitLegs()
    {
        _seed.TucJobs.Add(Outbound(j => { j.UcjbId = 501; j.UcjbNumber = "E501"; j.ParentId = OutboundId; }));
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(409, result.StatusCode);
    }

    [Fact]
    public async Task BookReturn_AsksForAServiceWhenTheOutboundHasNone()
    {
        await SetOutboundAsync(j => j.UcjbSpeed = null);

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(422, result.StatusCode);
        await _commands.DidNotReceive().GenerateJobNumberAsync(Arg.Any<int>());
    }

    [Fact]
    public async Task BookReturn_LeavesAClearedReferenceBlank()
    {
        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest {RefA = ""}, TestContext.Current.CancellationToken);

        var job = await LoadJobAsync(result.JobId!.Value);
        Assert.True(string.IsNullOrEmpty(job.UcjbClientRefa));
        Assert.Equal("PO-9", job.UcjbClientRefb);
    }

    [Fact]
    public async Task BookReturn_BooksOnceWhenTheSameKeyIsSubmittedTwiceAtOnce()
    {
        var request = new ReturnJobRequest {IdempotencyKey = "dbl"};

        var results = await Task.WhenAll(
            Sut().BookReturnAsync(OutboundId, request, TestContext.Current.CancellationToken),
            Sut().BookReturnAsync(OutboundId, request, TestContext.Current.CancellationToken));

        Assert.All(results, r => Assert.True(r.Success));
        Assert.Equal(results[0].JobId, results[1].JobId);
        await using var ctx = _db.CreateContext();
        Assert.Equal(1, await ctx.TucJobs.CountAsync(j => j.InformationParentId == OutboundId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BookReturn_KeepsTheCreatedJobAndSaysSoWhenALaterStepFails()
    {
        _commands.AddEntityAsync(Arg.Any<TucNote>()).Returns<Task>(_ => throw new InvalidOperationException("notes down"));

        var result = await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest {IdempotencyKey = "k9"}, TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.NotNull(result.Message);
        var job = await LoadJobAsync(result.JobId!.Value);
        Assert.Equal(OutboundId, job.InformationParentId);
        Assert.Equal(result.JobId, (await Sut().BookReturnAsync(OutboundId, new ReturnJobRequest {IdempotencyKey = "k9"}, TestContext.Current.CancellationToken)).JobId);
    }

    [Fact]
    public async Task BookReturn_ReturnsNotFoundForAnUnknownJob()
    {
        var result = await Sut().BookReturnAsync(9999, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(404, result.StatusCode);
    }

    [Fact]
    public async Task BookReturn_RefusesAVoidJobAndAJobThatIsAlreadyAReturn()
    {
        _seed.TucJobs.Add(Outbound(j => {j.UcjbId = 501; j.UcjbNumber = "E501"; j.UcjbVoid = true;}));
        _seed.TucJobs.Add(Outbound(j => {j.UcjbId = 502; j.UcjbNumber = "E502"; j.InformationParentId = OutboundId; j.UcjbOurRef = "Return of E500";}));
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var voided = await Sut().BookReturnAsync(501, new ReturnJobRequest(), TestContext.Current.CancellationToken);
        var again = await Sut().BookReturnAsync(502, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(409, voided.StatusCode);
        Assert.Equal(409, again.StatusCode);
        await _commands.DidNotReceive().CreateMinimalTucJobAsync(Arg.Any<CreateMinimalTucJobInputModel>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BookReturn_ABookRepeatedWithTheSameKeyReturnsTheFirstResultAndCreatesOneJob()
    {
        var request = new ReturnJobRequest {IdempotencyKey = "k1"};
        var sut = Sut();

        var first = await sut.BookReturnAsync(OutboundId, request, TestContext.Current.CancellationToken);
        var second = await sut.BookReturnAsync(OutboundId, request, TestContext.Current.CancellationToken);

        Assert.Equal(first.JobId, second.JobId);
        await _commands.Received(1).CreateMinimalTucJobAsync(Arg.Any<CreateMinimalTucJobInputModel>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BookReturn_ReadsTheLinesOfAnArchivedOutbound()
    {
        _seed.TucJobArchives.Add(new TucJobArchive
        {
            UcjbId = 600, UcjbNumber = "A600", UcjbClientId = ClientId, ContactId = ContactId, UcjbContact = "Pat Booker",
            UcjbSpeed = 4, UcjbSize = 2, PickupAddressLine1 = "Sender Pty", DeliveryAddressLine1 = "Receiver Pty",
            UcjbDate = TestDates.Today
        });
        _seed.TucJobItemsArchives.Add(new TucJobItemsArchive {JobId = 600, ItemId = 1, Items = 2, Weight = 3, Notes = "Archived box", ItemStatus = 0, SortOrder = 1});
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await Sut().BookReturnAsync(600, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        await using var ctx = _db.CreateContext();
        var line = await ctx.TucJobItems.AsNoTracking().SingleAsync(i => i.JobId == result.JobId, TestContext.Current.CancellationToken);
        Assert.Equal("Archived box", line.Notes);
        Assert.Equal(2, line.Items);
        Assert.DoesNotContain(_added.OfType<TucNote>(), n => n.JobId == 600);
    }

    [Fact]
    public async Task BookReturn_ReadsTheLinesOfABulkImportedOutboundFromTheBulkTables()
    {
        _seed.TucJobs.Add(new TucJob
        {
            UcjbId = 700, UcjbNumber = "B700", UcjbClientId = ClientId, ContactId = ContactId, UcjbContact = "Pat Booker",
            UcjbSpeed = 4, UcjbSize = 2, BulkParentId = 900, PickupAddressLine1 = "Sender Pty",
            DeliveryAddressLine1 = "Receiver Pty", UcjbDate = TestDates.Today
        });
        _seed.TblBulkJobItems.Add(new TblBulkJobItem {JobId = 900, ItemId = 1, Items = 4, Weight = 2, Notes = "Bulk satchel"});
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await Sut().BookReturnAsync(700, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        await using var ctx = _db.CreateContext();
        var line = await ctx.TucJobItems.AsNoTracking().SingleAsync(i => i.JobId == result.JobId, TestContext.Current.CancellationToken);
        Assert.Equal(("Bulk satchel", 4), (line.Notes, line.Items));
    }

    [Fact]
    public async Task GetDraft_OpensWithTheOutboundsValuesSwappedReadyToBook()
    {
        var draft = await Sut().GetDraftAsync(OutboundId, TestContext.Current.CancellationToken);

        Assert.NotNull(draft);
        Assert.Equal("Receiver Pty", draft.From.AddressLine1);
        Assert.Equal("Sender Pty", draft.To.AddressLine1);
        Assert.Equal("Pat Booker", draft.ContactName);
        Assert.Equal(ContactId, draft.ContactId);
        Assert.Equal(4, draft.SpeedId);
        Assert.Equal(2, draft.VehicleSizeId);
        Assert.Equal("Crisis Client", draft.AccountName);
        Assert.Contains("x", draft.ParcelSummary);
        Assert.Null(draft.Ineligible);
    }

    [Fact]
    public async Task GetDraft_IsNullForAnUnknownJobAndExplainsAnIneligibleOne()
    {
        Assert.Null(await Sut().GetDraftAsync(99999, TestContext.Current.CancellationToken));

        _seed.TucJobs.Add(new TucJob {UcjbId = 800, UcjbNumber = "V800", UcjbClientId = ClientId, UcjbVoid = true, UcjbDate = TestDates.Today});
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var draft = await Sut().GetDraftAsync(800, TestContext.Current.CancellationToken);

        Assert.NotNull(draft?.Ineligible);
    }

    [Fact]
    public async Task GetDraft_OffersTheJobsDepotWhenItHasOne()
    {
        _seed.TblBulkRegions.Add(new TblBulkRegion
        {
            BulkRegionId = 5, Name = "North depot", Active = true, FromCompany = "North Depot", FromAddress = "9 Depot Rd", FromSuburb = "North", AddressLine1 = "North Depot", AddressLine3 = "9 Depot Rd",
            PickupLatitude = -37.5m, PickupLongitude = 144.5m, Created = TestDates.Now, CreatedBy = "t", LastModified = TestDates.Now, LastModifiedBy = "t"
        });
        _seed.TucJobs.Add(new TucJob {UcjbId = 810, UcjbNumber = "D810", UcjbClientId = ClientId, DepotId = 5, UcjbDate = TestDates.Today});
        await _seed.SaveChangesAsync(TestContext.Current.CancellationToken);

        var draft = await Sut().GetDraftAsync(810, TestContext.Current.CancellationToken);

        Assert.Equal("North depot", draft?.DepotName);
        Assert.Equal("North Depot", draft?.Depot?.AddressLine1);
        Assert.Equal(-37.5m, draft?.Depot?.Latitude);
    }
}
