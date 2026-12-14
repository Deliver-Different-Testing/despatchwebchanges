using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Repositories;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using static DespatchWeb.Tests.Helpers.JobSeedBuilders;

namespace DespatchWeb.Tests.Repositories;

/// <summary>
/// Tests for JobRepository pricing breakdown operations.
/// Uses SQLite in-memory database to test repository operations.
/// </summary>
public class JobRepositoryPricingBreakdownTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly DespatchContext _context;
    private readonly IDbContextFactory<DespatchContext> _contextFactoryMock;
    private readonly ITenantInfoService _tenantInfoServiceMock = Substitute.For<ITenantInfoService>();
    private readonly IClearListEnvelopeService _clearListEnvelopeServiceMock = Substitute.For<IClearListEnvelopeService>();
    private readonly ICreateJobService _createJobServiceMock = Substitute.For<ICreateJobService>();
    private readonly FakeTenantClock _clock = new(TestDates.Now);

    public JobRepositoryPricingBreakdownTests()
    {
        _context = _db.CreateContext();
        _contextFactoryMock = SqliteTestDatabase.CreateFactoryMock(_context);

        _tenantInfoServiceMock.GetTenantTimeZone().Returns("New Zealand Standard Time");
        _tenantInfoServiceMock.IsUsTenant().Returns(false);
        _tenantInfoServiceMock.GetStaffId().Returns(1);

        _context.TucNoteTypes.Add(new TucNoteType
        {
            NoteTypeId = 1,
            NoteTypeName = "Internal Note",
            IsActive = true,
            IsPublic = false,
            IsSystemDefined = true
        });
        _context.SaveChanges();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _context.DisposeAsync();
        await _db.DisposeAsync();
    }

    private JobRepository CreateRepository() => new(
        _contextFactoryMock,
        _tenantInfoServiceMock,
        _clock,
        _clearListEnvelopeServiceMock,
        _createJobServiceMock,
        Substitute.For<ICourierRepository>(),
        Substitute.For<ISuburbResolver>()
    );

    [Fact]
    public async Task GetJobPriceBreakdownAsync_WithLiveJob_ReturnsBreakdowns()
    {
        const int jobId = 100;
        _context.TucJobs.Add(CreateJob(jobId, "JOB001"));
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, jobId, null, "Base Charge", 100.00m),
            CreatePricingBreakdown(2, jobId, null, "Fuel Surcharge", 15.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(jobId, isPrebook: false, isArchived: false);

        Assert.Equal(2, result.Count);
        Assert.Contains(result, b => b.Name == "Base Charge" && b.Amount == 100.00m);
        Assert.Contains(result, b => b.Name == "Fuel Surcharge" && b.Amount == 15.00m);
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_WithArchivedJob_ReturnsArchiveBreakdowns()
    {
        const int jobId = 100;
        _context.TucJobArchives.Add(CreateArchivedJob(jobId, "ARCH001"));
        _context.PricingBreakdownArchives.AddRange(
            CreatePricingBreakdownArchive(1, jobId, "Base Charge", 200.00m),
            CreatePricingBreakdownArchive(2, jobId, "Fuel Surcharge", 25.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(jobId, isPrebook: false, isArchived: true);

        Assert.Equal(2, result.Count);
        Assert.Contains(result, b => b.Name == "Base Charge" && b.Amount == 200.00m);
        Assert.Contains(result, b => b.Name == "Fuel Surcharge" && b.Amount == 25.00m);
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_WithPrebookJob_ReturnsPrebookBreakdowns()
    {
        const int prebookId = 100;
        _context.TucJobBookings.Add(CreatePrebookJob(prebookId, "PREBOOK001"));
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, null, prebookId, "Prebook Base", 150.00m),
            CreatePricingBreakdown(2, null, prebookId, "Prebook Surcharge", 20.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(prebookId, isPrebook: true, isArchived: false);

        Assert.Equal(2, result.Count);
        Assert.Contains(result, b => b.Name == "Prebook Base" && b.Amount == 150.00m);
        Assert.Contains(result, b => b.PrebookJobId == prebookId);
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_WithNoBreakdowns_ReturnsEmptyList()
    {
        const int jobId = 100;
        _context.TucJobs.Add(CreateJob(jobId, "JOB001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(jobId, isPrebook: false, isArchived: false);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_OnlyReturnsBreakdownsForSpecificJob()
    {
        const int jobId1 = 100;
        const int jobId2 = 101;
        _context.TucJobs.AddRange(
            CreateJob(jobId1, "JOB001"),
            CreateJob(jobId2, "JOB002")
        );
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, jobId1, null, "Job 1 Charge", 100.00m),
            CreatePricingBreakdown(2, jobId2, null, "Job 2 Charge", 200.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(jobId1, isPrebook: false, isArchived: false);

        Assert.Single(result);
        Assert.Equal("Job 1 Charge", result[0].Name);
    }


    [Fact]
    public async Task GetJobPriceBreakdownAsync_ForSplitLeg_ReturnsOnlyThatLegsLines()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            CreateSplitParent(parentId, "KT1314V"),
            CreateSplitLeg(legA, "KT1314VA", parentId),
            CreateSplitLeg(legB, "KT1314VB", parentId));
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, parentId, null, "Base Part A", 44.80m, 22.40m, legA),
            CreatePricingBreakdown(2, parentId, null, "Congestion Part A", 6.30m, 4.20m, legA),
            CreatePricingBreakdown(3, parentId, null, "Base Part B", 19.20m, 9.60m, legB),
            CreatePricingBreakdown(4, parentId, null, "Congestion Part B", 2.70m, 1.80m, legB));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var legAResult = await repository.GetJobPriceBreakdownAsync(legA, isPrebook: false, isArchived: false);
        var legBResult = await repository.GetJobPriceBreakdownAsync(legB, isPrebook: false, isArchived: false);
        var parentResult = await repository.GetJobPriceBreakdownAsync(parentId, isPrebook: false, isArchived: false);

        Assert.Equal(["Base Part A", "Congestion Part A"], legAResult.Select(r => r.Name).Order());
        Assert.Equal(51.10m, legAResult.Sum(r => r.Amount));
        Assert.Equal(["Base Part B", "Congestion Part B"], legBResult.Select(r => r.Name).Order());
        Assert.Equal(21.90m, legBResult.Sum(r => r.Amount));

        Assert.Equal(4, parentResult.Count);
        Assert.Equal(73.00m, parentResult.Sum(r => r.Amount));
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_ForLegacySplitLeg_StillFallsBackToTheParentsLines()
    {
        const int parentId = 100;
        const int legA = 101;
        _context.TucJobs.AddRange(
            CreateSplitParent(parentId, "OLD001"),
            CreateSplitLeg(legA, "OLD001A", parentId));
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, parentId, null, "Base", 64.00m, 32.00m),
            CreatePricingBreakdown(2, parentId, null, "Congestion", 9.00m, 6.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(legA, isPrebook: false, isArchived: false);

        Assert.Equal(["Base", "Congestion"], result.Select(r => r.Name).Order());
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_ForNewModelSplitLeg_ReturnsItsDerivedAllocationRows()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            CreateSplitParent(parentId, "KT4071V"),
            CreateSplitLeg(legA, "KT4071VA", parentId),
            CreateSplitLeg(legB, "KT4071VB", parentId));
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, parentId, null, "Base", 64.00m, 32.00m),
            CreatePricingBreakdown(2, parentId, null, "Congestion", 9.00m, 6.00m));
        _context.PricingBreakdownAllocations.AddRange(
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 80m, ChargeAmount = 51.20m, CostAmount = 25.60m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = 20m, ChargeAmount = 12.80m, CostAmount = 6.40m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 2, LegJobId = legA, SharePercent = 80m, ChargeAmount = 7.20m, CostAmount = 4.80m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 2, LegJobId = legB, SharePercent = 20m, ChargeAmount = 1.80m, CostAmount = 1.20m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var legAResult = await repository.GetJobPriceBreakdownAsync(legA, isPrebook: false, isArchived: false);
        var legBResult = await repository.GetJobPriceBreakdownAsync(legB, isPrebook: false, isArchived: false);
        var parentResult = await repository.GetJobPriceBreakdownAsync(parentId, isPrebook: false, isArchived: false);

        Assert.Equal(["Base", "Congestion"], legAResult.Select(r => r.Name).Order());
        Assert.Equal(58.40m, legAResult.Sum(r => r.Amount));
        Assert.Equal(30.40m, legAResult.Sum(r => r.CostAmount));

        Assert.Equal(["Base", "Congestion"], legBResult.Select(r => r.Name).Order());
        Assert.Equal(14.60m, legBResult.Sum(r => r.Amount));

        Assert.Equal(2, parentResult.Count);
        Assert.Equal(73.00m, parentResult.Sum(r => r.Amount));
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_ForSplitLegWithNoLinesOfItsOwn_ReturnsEmpty()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            CreateSplitParent(parentId, "KT1314V"),
            CreateSplitLeg(legA, "KT1314VA", parentId),
            CreateSplitLeg(legB, "KT1314VB", parentId));
        _context.PricingBreakdowns.Add(
            CreatePricingBreakdown(1, parentId, null, "Base Part A", 89.00m, 50.00m, legA));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(legB, isPrebook: false, isArchived: false);

        Assert.Empty(result);
    }

    [Fact]
    public async Task GetJobPriceBreakdownAsync_WithNonExistentArchivedJob_ReturnsEmptyList()
    {
        var repository = CreateRepository();

        var result = await repository.GetJobPriceBreakdownAsync(999, isPrebook: false, isArchived: true);

        Assert.Empty(result);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithReason_RecordsReasonRowWithJobAmounts()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Hotel", Amount = 50m, ChildJobId = 100, Reason = "  Overnight stay  " });

        var entry = Assert.Single(_context.JobDeliveryJourneys.Where(j => j.JobId == 100 && j.FieldName == "PricingChangeReason"));
        Assert.Equal("Overnight stay", entry.Comments);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_WithReason_RecordsReasonRow()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, 100, null, "Line", 10m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 1, Name = "Line", Amount = 20m, JobId = 100, Reason = "Customer agreed" });

        var entry = Assert.Single(_context.JobDeliveryJourneys.Where(j => j.JobId == 100 && j.FieldName == "PricingChangeReason"));
        Assert.Equal("Customer agreed", entry.Comments);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_ChildJobIdDiffersFromJobId_RecordsReasonOnlyOnChangedJob()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        _context.TucJobs.Add(CreateJob(101, "JOB002"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, 100, null, "Line", 10m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 1, Name = "Line", Amount = 20m, JobId = 100, ChildJobId = 101, Reason = "Customer agreed" });

        Assert.Empty(_context.JobDeliveryJourneys.Where(j => j.JobId == 101 && j.FieldName == "PricingChangeReason"));
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_ChargeNotOnJob_RecordsNoReasonRow()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var applied = await CreateRepository().UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 999, Name = "Line", Amount = 20m, JobId = 100, Reason = "Customer agreed" });

        Assert.False(applied);
        Assert.Empty(_context.JobDeliveryJourneys.Where(j => j.FieldName == "PricingChangeReason"));
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_ChargeNotOnJob_RecordsNoReasonRow()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().DeleteJobPriceBreakdownAsync(999, 100, isArchived: false, reason: "Charged twice");

        Assert.Empty(_context.JobDeliveryJourneys.Where(j => j.FieldName == "PricingChangeReason"));
    }

    private void AddRuleCharge(int jobId, int chargeId, string name)
    {
        _context.AccessorialCharges.Add(new AccessorialCharge { AccessorialChargeId = chargeId, Name = name, ChargeType = "flat" });
        _context.JobAccessorialCharges.Add(new JobAccessorialCharge
        {
            JobId = jobId, AccessorialChargeId = chargeId, AppliedByRule = true, CalculatedAmount = 20m, ItemCount = 1,
            AddedAtStage = "system", CreatedBy = "System", LastModifiedBy = "System"
        });
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_SuppressRuleCharge_RecordsSuppressionForTheRuleCharge()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, 100, null, "Maomao", 20m));
        AddRuleCharge(100, 7, "Maomao");
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().DeleteJobPriceBreakdownAsync(1, 100, isArchived: false, reason: "Not needed", suppressRuleCharge: true);

        var suppression = Assert.Single(_context.JobAccessorialChargeSuppressions);
        Assert.Equal((100, 7), (suppression.JobId, suppression.AccessorialChargeId));
        Assert.Empty(_context.JobAccessorialCharges.Where(j => j.JobId == 100 && j.AccessorialChargeId == 7));
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_SuppressNotRequested_RecordsNoSuppression()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, 100, null, "Maomao", 20m));
        AddRuleCharge(100, 7, "Maomao");
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().DeleteJobPriceBreakdownAsync(1, 100, isArchived: false, reason: "Not needed");

        Assert.Empty(_context.JobAccessorialChargeSuppressions);
        Assert.Single(_context.JobAccessorialCharges.Where(j => j.AccessorialChargeId == 7));
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_SuppressOnALineThatIsNotARuleCharge_RecordsNoSuppression()
    {
        _context.TucJobs.Add(CreateJob(100, "JOB001"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, 100, null, "Base", 20m));
        AddRuleCharge(100, 7, "Maomao");
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().DeleteJobPriceBreakdownAsync(1, 100, isArchived: false, reason: "Not needed", suppressRuleCharge: true);

        Assert.Empty(_context.JobAccessorialChargeSuppressions);
        Assert.Single(_context.JobAccessorialCharges.Where(j => j.AccessorialChargeId == 7));
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_WithReasonOnArchivedJob_RecordsArchiveReasonRow()
    {
        _context.TucJobArchives.Add(CreateArchivedJob(100, "ARCH001"));
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, 100, "Line", 10m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().DeleteJobPriceBreakdownAsync(1, 100, isArchived: true, reason: "Charged twice");

        var entry = Assert.Single(_context.JobDeliveryJourneyArchives.Where(j => j.JobId == 100 && j.FieldName == "PricingChangeReason"));
        Assert.Equal("Charged twice", entry.Comments);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_PrebookWithReason_RecordsThePrebookReason()
    {
        _context.TucJobBookings.Add(CreatePrebookJob(200, "PREBOOK001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Hotel", Amount = 50m, PrebookJobId = 200, Reason = "Overnight stay" });

        Assert.Empty(_context.JobDeliveryJourneys.Where(j => j.FieldName == "PricingChangeReason"));
        var row = Assert.Single(_context.PrebookPricingReasons);
        Assert.Equal(200, row.PrebookJobId);
        Assert.Equal("Overnight stay", row.Reason);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_SplitChildPrebookWithReason_RecordsTheReasonAgainstTheParentBooking()
    {
        var parent = CreatePrebookJob(200, "PREBOOK001");
        var child = CreatePrebookJob(201, "PREBOOK001A");
        child.BookingParentId = 200;
        _context.TucJobBookings.AddRange(parent, child);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Hotel", Amount = 50m, PrebookJobId = 201, Reason = "Overnight stay" });

        var row = Assert.Single(_context.PrebookPricingReasons);
        Assert.Equal(200, row.PrebookJobId);
        Assert.Equal(await _context.TucJobBookings.Where(b => b.UcbkId == 200).Select(b => b.UcbkAmount).SingleAsync(
            TestContext.Current.CancellationToken), decimal.Parse(row.NewValue!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_PrebookChargeWithReason_RecordsThePrebookReason()
    {
        _context.TucJobBookings.Add(CreatePrebookJob(200, "PREBOOK001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var repository = CreateRepository();
        var chargeId = await repository.AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Hotel", Amount = 50m, PrebookJobId = 200 });

        await repository.DeleteJobPriceBreakdownAsync(chargeId, 200, isArchived: false, reason: "Entered twice");

        Assert.Empty(_context.JobDeliveryJourneys.Where(j => j.FieldName == "PricingChangeReason"));
        Assert.Equal("Entered twice", Assert.Single(_context.PrebookPricingReasons.Where(p => p.NewValue == "0.00")).Reason);
    }

    [Fact]
    public async Task SimpleRepriceJobManualAsync_PrebookWithReason_RecordsThePrebookReason()
    {
        var booking = CreatePrebookJob(200, "PREBOOK001");
        booking.UcbkAmount = 80m;
        _context.TucJobBookings.Add(booking);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().SimpleRepriceJobManualAsync(
            new SimpleRepriceJobModel { JobId = 200, IsPrebook = true, NewPrice = 95m, Reason = "Agreed with client" });

        var row = Assert.Single(_context.PrebookPricingReasons);
        Assert.Equal("80.00", row.OldValue);
        Assert.Equal("95.00", row.NewValue);
        Assert.Equal("Agreed with client", row.Reason);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithLiveJob_AddsToLiveTable()
    {
        const int jobId = 100;
        _context.TucJobs.Add(CreateJob(jobId, "JOB001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            Name = "New Charge",
            Amount = 50.00m,
            ChildJobId = jobId,
            CostAmount = 25.00m
        };

        var repository = CreateRepository();

        var chargeId = await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: false);

        Assert.True(chargeId > 0);
        var breakdown = await _context.PricingBreakdowns.FirstOrDefaultAsync(p => p.PricingBreakdownId == chargeId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(breakdown);
        Assert.Equal("New Charge", breakdown.ChargeName);
        Assert.Equal(50.00m, breakdown.ChargeAmount);
        Assert.Equal(jobId, breakdown.JobId);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithArchivedJob_AddsToArchiveTable()
    {
        const int jobId = 100;
        _context.TucJobArchives.Add(CreateArchivedJob(jobId, "ARCH001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            Name = "Archive Charge",
            Amount = 75.00m,
            ChildJobId = jobId,
            CostAmount = 30.00m
        };

        var repository = CreateRepository();

        var chargeId = await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: true);

        Assert.True(chargeId > 0);
        var breakdown = await _context.PricingBreakdownArchives.FirstOrDefaultAsync(p => p.PricingBreakdownId == chargeId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(breakdown);
        Assert.Equal("Archive Charge", breakdown.ChargeName);
        Assert.Equal(75.00m, breakdown.ChargeAmount);
        Assert.Equal(jobId, breakdown.JobId);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithPrebookJob_AddsToPrebookBreakdowns()
    {
        const int prebookId = 100;
        _context.TucJobBookings.Add(CreatePrebookJob(prebookId, "PREBOOK001"));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            Name = "Prebook Charge",
            Amount = 60.00m,
            PrebookJobId = prebookId,
            CostAmount = 35.00m
        };

        var repository = CreateRepository();

        var chargeId = await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: false);

        Assert.True(chargeId > 0);
        var breakdown = await _context.PricingBreakdowns.FirstOrDefaultAsync(p => p.PricingBreakdownId == chargeId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(breakdown);
        Assert.Equal("Prebook Charge", breakdown.ChargeName);
        Assert.Equal(prebookId, breakdown.PrebookJobId);
        Assert.Null(breakdown.JobId);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithNoJobOrPrebook_ReturnsZero()
    {
        var viewModel = new ChargeViewModel
        {
            Name = "Invalid Charge",
            Amount = 50.00m
        };

        var repository = CreateRepository();

        var chargeId = await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: false);

        Assert.Equal(0, chargeId);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_WithLiveJob_UpdatesBreakdown()
    {
        const int jobId = 100;
        const int chargeId = 1;
        _context.TucJobs.Add(CreateJob(jobId, "JOB001"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(chargeId, jobId, null, "Original", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            ChargeId = chargeId,
            JobId = jobId,
            Name = "Updated",
            Amount = 150.00m,
            CostAmount = 50.00m
        };

        var repository = CreateRepository();

        await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: false);

        _context.ChangeTracker.Clear();
        var breakdown = await _context.PricingBreakdowns.FirstOrDefaultAsync(p => p.PricingBreakdownId == chargeId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(breakdown);
        Assert.Equal("Updated", breakdown.ChargeName);
        Assert.Equal(150.00m, breakdown.ChargeAmount);
        Assert.Equal(50.00m, breakdown.CostAmount);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_WithArchivedJob_UpdatesArchiveBreakdown()
    {
        const int jobId = 100;
        const int chargeId = 1;
        _context.TucJobArchives.Add(CreateArchivedJob(jobId, "ARCH001"));
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(chargeId, jobId, "Original", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            ChargeId = chargeId,
            JobId = jobId,
            Name = "Updated Archive",
            Amount = 175.00m,
            CostAmount = 60.00m
        };

        var repository = CreateRepository();

        await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: true);

        _context.ChangeTracker.Clear();
        var breakdown = await _context.PricingBreakdownArchives.FirstOrDefaultAsync(p => p.PricingBreakdownId == chargeId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(breakdown);
        Assert.Equal("Updated Archive", breakdown.ChargeName);
        Assert.Equal(175.00m, breakdown.ChargeAmount);
        Assert.Equal(60.00m, breakdown.CostAmount);
    }

    [Fact]
    public async Task ArchivedPriceBreakdownEdits_RecordArchiveNoteAndJourneyRow()
    {
        const int jobId = 100;
        _tenantInfoServiceMock.GetStaffIdOrNull().Returns(1);
        _context.TucJobArchives.Add(CreateArchivedJob(jobId, "ARCH001"));
        _context.PricingBreakdownArchives.AddRange(
            CreatePricingBreakdownArchive(1, jobId, "Original", 100.00m),
            CreatePricingBreakdownArchive(2, jobId, "ToDelete", 10.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 1, JobId = jobId, Name = "Updated", Amount = 175.00m }, isArchived: true);
        await repository.AddJobPriceBreakdownAsync(
            new ChargeViewModel { ChildJobId = jobId, Name = "Added", Amount = 5.00m }, isArchived: true);
        await repository.DeleteJobPriceBreakdownAsync(2, 100, isArchived: true);

        _context.ChangeTracker.Clear();
        var notes = await _context.TucNoteArchives.Where(n => n.JobId == jobId)
            .ToListAsync(TestContext.Current.CancellationToken);
        var journeys = await _context.JobDeliveryJourneyArchives.Where(j => j.JobId == jobId)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, notes.Count);
        Assert.Contains(notes, n => n.NoteText.Contains("Updated") && n.NoteText.Contains("charge amount changed"));
        Assert.Contains(notes, n => n.NoteText.Contains("Added"));
        Assert.Contains(notes, n => n.NoteText.Contains("Deleted") && n.NoteText.Contains("ToDelete"));
        Assert.Equal(3, journeys.Count(j => j.FieldName == "PricingChangeReason" && j.Comments == string.Empty));
        Assert.Equal(6, journeys.Count);
        Assert.All(journeys, j => Assert.Equal(nameof(DeliveryJourneyChangeType.JobUpdate), j.ChangeType));
        Assert.All(journeys, j => Assert.Equal(1, j.StaffId));
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_WithNoJobOrPrebook_DoesNothing()
    {
        var viewModel = new ChargeViewModel
        {
            ChargeId = 1,
            Name = "Invalid Update",
            Amount = 50.00m
        };

        var repository = CreateRepository();

        var exception = await Record.ExceptionAsync(Act);
        Assert.Null(exception);
        return;

        async Task Act() => await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: false);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_WithNonExistentChargeId_DoesNothing()
    {
        var viewModel = new ChargeViewModel
        {
            ChargeId = 999,
            JobId = 100,
            Name = "Non-existent",
            Amount = 50.00m
        };

        var repository = CreateRepository();

        var exception = await Record.ExceptionAsync(Act);
        Assert.Null(exception);
        return;

        async Task Act() => await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: false);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_WithLiveBreakdown_DeletesFromLiveTable()
    {
        const int jobId = 100;
        const int chargeId = 1;
        _context.TucJobs.Add(CreateJob(jobId, "JOB001"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(chargeId, jobId, null, "To Delete", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(chargeId, 100, isArchived: false);

        var breakdown = await _context.PricingBreakdowns.FirstOrDefaultAsync(p => p.PricingBreakdownId == chargeId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(breakdown);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_WithArchivedBreakdown_DeletesFromArchiveTable()
    {
        const int jobId = 100;
        const int chargeId = 1;
        _context.TucJobArchives.Add(CreateArchivedJob(jobId, "ARCH001"));
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(chargeId, jobId, "Archive To Delete", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(chargeId, 100, isArchived: true);

        var breakdown = await _context.PricingBreakdownArchives.FirstOrDefaultAsync(p => p.PricingBreakdownId == chargeId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(breakdown);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_WithNonExistentChargeId_DoesNotThrow()
    {
        var repository = CreateRepository();

        var exception = await Record.ExceptionAsync(Act);
        Assert.Null(exception);
        return;

        async Task Act() => await repository.DeleteJobPriceBreakdownAsync(999, 100, isArchived: false);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_OnlyDeletesSpecificBreakdown()
    {
        const int jobId = 100;
        _context.TucJobs.Add(CreateJob(jobId, "JOB001"));
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, jobId, null, "Keep", 100.00m),
            CreatePricingBreakdown(2, jobId, null, "Delete", 200.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(2, 100, isArchived: false);

        var remaining = await _context.PricingBreakdowns.ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Single(remaining);
        Assert.Equal("Keep", remaining.First().ChargeName);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithLiveJob_SyncsUcjbAmountToBreakdownSum()
    {
        const int jobId = 100;
        _context.TucJobs.Add(new TucJob { UcjbId = jobId, UcjbNumber = "JOB001", UcjbAmount = 0m });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, jobId, null, "Existing", 50.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            Name = "New Charge",
            Amount = 75.00m,
            ChildJobId = jobId,
            CostAmount = 25.00m
        };

        var repository = CreateRepository();

        await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: false);

        _context.ChangeTracker.Clear();
        var job = await _context.TucJobs.FirstAsync(j => j.UcjbId == jobId, TestContext.Current.CancellationToken);
        Assert.Equal(125.00m, job.UcjbAmount);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithArchivedJob_SyncsUcjbAmountToBreakdownSum()
    {
        const int jobId = 100;
        _context.TucJobArchives.Add(new TucJobArchive { UcjbId = jobId, UcjbNumber = "ARCH001", UcjbAmount = 0m });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, jobId, "Existing", 80.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            Name = "Archive Charge",
            Amount = 45.00m,
            ChildJobId = jobId,
            CostAmount = 20.00m
        };

        var repository = CreateRepository();

        await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: true);

        _context.ChangeTracker.Clear();
        var job = await _context.TucJobArchives.FirstAsync(j => j.UcjbId == jobId, TestContext.Current.CancellationToken);
        Assert.Equal(125.00m, job.UcjbAmount);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_WithPrebookJob_SyncsUcbkAmountToBreakdownSum()
    {
        const int prebookId = 100;
        _context.TucJobBookings.Add(new TucJobBooking { UcbkId = prebookId, UcbkJobNumber = "PB001", UcbkAmount = 0m });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, null, prebookId, "Existing", 30.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            Name = "New Prebook Charge",
            Amount = 90.00m,
            PrebookJobId = prebookId,
            CostAmount = 40.00m
        };

        var repository = CreateRepository();

        await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: false);

        _context.ChangeTracker.Clear();
        var booking = await _context.TucJobBookings.FirstAsync(j => j.UcbkId == prebookId, TestContext.Current.CancellationToken);
        Assert.Equal(120.00m, booking.UcbkAmount);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_WithLiveJob_SyncsUcjbAmountToNewSum()
    {
        const int jobId = 100;
        _context.TucJobs.Add(new TucJob { UcjbId = jobId, UcjbNumber = "JOB001", UcjbAmount = 150.00m });
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, jobId, null, "Line A", 100.00m),
            CreatePricingBreakdown(2, jobId, null, "Line B", 50.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            ChargeId = 1,
            JobId = jobId,
            Name = "Line A",
            Amount = 200.00m,
            CostAmount = 80.00m
        };

        var repository = CreateRepository();

        await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: false);

        _context.ChangeTracker.Clear();
        var job = await _context.TucJobs.FirstAsync(j => j.UcjbId == jobId, TestContext.Current.CancellationToken);
        Assert.Equal(250.00m, job.UcjbAmount);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_WithArchivedJob_SyncsUcjbAmountToNewSum()
    {
        const int jobId = 100;
        _context.TucJobArchives.Add(new TucJobArchive { UcjbId = jobId, UcjbNumber = "ARCH001", UcjbAmount = 100.00m });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, jobId, "Existing", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var viewModel = new ChargeViewModel
        {
            ChargeId = 1,
            JobId = jobId,
            Name = "Existing",
            Amount = 175.00m,
            CostAmount = 60.00m
        };

        var repository = CreateRepository();

        await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: true);

        _context.ChangeTracker.Clear();
        var job = await _context.TucJobArchives.FirstAsync(j => j.UcjbId == jobId, TestContext.Current.CancellationToken);
        Assert.Equal(175.00m, job.UcjbAmount);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_WithLiveBreakdown_SyncsUcjbAmountToRemainingSum()
    {
        const int jobId = 100;
        _context.TucJobs.Add(new TucJob { UcjbId = jobId, UcjbNumber = "JOB001", UcjbAmount = 150.00m });
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, jobId, null, "Keep", 100.00m),
            CreatePricingBreakdown(2, jobId, null, "Remove", 50.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(2, 100, isArchived: false);

        _context.ChangeTracker.Clear();
        var job = await _context.TucJobs.FirstAsync(j => j.UcjbId == jobId, TestContext.Current.CancellationToken);
        Assert.Equal(100.00m, job.UcjbAmount);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_WithArchivedBreakdown_SyncsUcjbAmountToRemainingSum()
    {
        const int jobId = 100;
        _context.TucJobArchives.Add(new TucJobArchive { UcjbId = jobId, UcjbNumber = "ARCH001", UcjbAmount = 200.00m });
        _context.PricingBreakdownArchives.AddRange(
            CreatePricingBreakdownArchive(1, jobId, "Keep", 120.00m),
            CreatePricingBreakdownArchive(2, jobId, "Remove", 80.00m)
        );
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(2, 100, isArchived: true);

        _context.ChangeTracker.Clear();
        var job = await _context.TucJobArchives.FirstAsync(j => j.UcjbId == jobId, TestContext.Current.CancellationToken);
        Assert.Equal(120.00m, job.UcjbAmount);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_WithLastLiveBreakdown_ZeroesUcjbAmount()
    {
        const int jobId = 100;
        _context.TucJobs.Add(new TucJob { UcjbId = jobId, UcjbNumber = "JOB001", UcjbAmount = 100.00m });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, jobId, null, "Only line", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(1, 100, isArchived: false);

        _context.ChangeTracker.Clear();
        var job = await _context.TucJobs.FirstAsync(j => j.UcjbId == jobId, TestContext.Current.CancellationToken);
        Assert.Equal(0m, job.UcjbAmount);
    }


    [Fact]
    public async Task AddJobPriceBreakdownAsync_OnSplitChild_Throws()
    {
        const int parentId = 100;
        const int legId = 101;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legId, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        var viewModel = new ChargeViewModel { Name = "New Charge", Amount = 10.00m, ChildJobId = legId };

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: false));

        Assert.Empty(await _context.PricingBreakdowns.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_OnSplitParent_SeedsAllocationRowOnEveryCurrentLeg()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild },
            new TucJob { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, parentId, null, "Base", 100.00m));
        _context.PricingBreakdownAllocations.AddRange(
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 50m, ChargeAmount = 50.00m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = 50m, ChargeAmount = 50.00m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        var viewModel = new ChargeViewModel { Name = "Congestion", Amount = 20.00m, ChildJobId = parentId };

        var chargeId = await repository.AddJobPriceBreakdownAsync(viewModel, isArchived: false);

        _context.ChangeTracker.Clear();
        var allocations = await _context.PricingBreakdownAllocations
            .Where(a => a.ParentPricingBreakdownId == chargeId)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, allocations.Count);
        Assert.Equal(20.00m, allocations.Sum(a => a.ChargeAmount));

        var legAJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var legBJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        Assert.Equal(60.00m, legAJob.UcjbAmount);
        Assert.Equal(60.00m, legBJob.UcjbAmount);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_OnSplitChild_Throws()
    {
        const int parentId = 100;
        const int legId = 101;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legId, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, parentId, null, "Base", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        var viewModel = new ChargeViewModel { ChargeId = 1, Name = "Base", Amount = 999.00m, JobId = parentId, ChildJobId = legId };

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: false));

        _context.ChangeTracker.Clear();
        var item = await _context.PricingBreakdowns.FirstAsync(p => p.PricingBreakdownId == 1, TestContext.Current.CancellationToken);
        Assert.Equal(100.00m, item.ChargeAmount);
    }

    [Fact]
    public async Task UpdateJobPriceBreakdownAsync_OnSplitParent_RewritesLegHeadersFromTheNewAmount()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild },
            new TucJob { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, parentId, null, "Base", 100.00m));
        _context.PricingBreakdownAllocations.AddRange(
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 70m, ChargeAmount = 70.00m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = 30m, ChargeAmount = 30.00m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        var viewModel = new ChargeViewModel { ChargeId = 1, Name = "Base", Amount = 200.00m, JobId = parentId };

        await repository.UpdateJobPriceBreakdownAsync(viewModel, isArchived: false);

        _context.ChangeTracker.Clear();
        var legAJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var legBJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        Assert.Equal(140.00m, legAJob.UcjbAmount);
        Assert.Equal(60.00m, legBJob.UcjbAmount);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_OnLegacySplitChildRow_DeletesAndRecalculatesLegAmount()
    {
        const int parentId = 100;
        const int legId = 101;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent, UcjbAmount = 80.00m },
            new TucJob { UcjbId = legId, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, UcjbAmount = 80.00m });
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, parentId, null, "Base Part A", 50.00m, childJobId: legId),
            CreatePricingBreakdown(2, parentId, null, "Fuel Part A", 30.00m, childJobId: legId));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(2, 100, isArchived: false);

        _context.ChangeTracker.Clear();
        Assert.Equal(1, await _context.PricingBreakdowns.CountAsync(TestContext.Current.CancellationToken));
        var legJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legId, TestContext.Current.CancellationToken);
        Assert.Equal(50.00m, legJob.UcjbAmount);
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_OnArchivedLegacySplitChildRow_Deletes()
    {
        const int parentId = 100;
        const int legId = 101;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legId, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdownArchives.Add(
            CreatePricingBreakdownArchive(1, parentId, "Base Part A", 50.00m, childJobId: legId));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(1, 100, isArchived: true);

        Assert.Empty(await _context.PricingBreakdownArchives.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_OnSplitParent_RewritesLegHeadersExcludingTheRemovedItem()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild },
            new TucJob { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, parentId, null, "Base", 100.00m),
            CreatePricingBreakdown(2, parentId, null, "Congestion", 20.00m));
        _context.PricingBreakdownAllocations.AddRange(
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 50m, ChargeAmount = 50.00m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = 50m, ChargeAmount = 50.00m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 2, LegJobId = legA, SharePercent = 50m, ChargeAmount = 10.00m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 2, LegJobId = legB, SharePercent = 50m, ChargeAmount = 10.00m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await repository.DeleteJobPriceBreakdownAsync(2, 100, isArchived: false);

        _context.ChangeTracker.Clear();
        var legAJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var legBJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);

        Assert.Equal(50.00m, legAJob.UcjbAmount);
        Assert.Equal(50.00m, legBJob.UcjbAmount);
    }

    [Fact]
    public async Task GetSplitPricingLockStateAsync_LiveParentAndLegs_EverythingUnlocked()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild },
            new TucJob { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var state = await repository.GetSplitPricingLockStateAsync(parentId);

        Assert.False(state.RevenueLocked);
        Assert.Null(state.RevenueLockReason);
        Assert.False(state.ShareLocked);
        Assert.Null(state.ShareLockReason);
        Assert.Equal(2, state.PerLegCostLocks.Count);
        Assert.All(state.PerLegCostLocks.Values, l => Assert.False(l.Locked));
    }

    [Fact]
    public async Task GetSplitPricingLockStateAsync_ArchivedParentInvoiced_LocksRevenueAndShare()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, UcjbInvoiceNo = 555, Invoice = RealInvoice(555) },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var state = await repository.GetSplitPricingLockStateAsync(parentId);

        Assert.True(state.RevenueLocked);
        Assert.Equal("Invoiced", state.RevenueLockReason);
        Assert.True(state.ShareLocked);
        Assert.Equal("Invoiced", state.ShareLockReason);
        Assert.All(state.PerLegCostLocks.Values, l => Assert.False(l.Locked));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(555)]
    public async Task GetSplitPricingLockStateAsync_ArchivedParentInvoiceNoNotARealInvoice_IsNotLocked(int invoiceNo)
    {
        const int parentId = 100;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, UcjbInvoiceNo = invoiceNo },
            new TucJobArchive { UcjbId = 101, UcjbNumber = "J100A", ParentId = parentId },
            new TucJobArchive { UcjbId = 102, UcjbNumber = "J100B", ParentId = parentId });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var state = await CreateRepository().GetSplitPricingLockStateAsync(parentId);

        Assert.False(state.RevenueLocked);
        Assert.False(state.ShareLocked);
    }

    [Fact]
    public async Task GetSplitPricingLockStateAsync_OneLegSettled_LocksThatLegOnlyAndShare()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.CourierSettlementBatches.Add(new CourierSettlementBatch { Id = 1, Created = new DateTime(2026, 9, 12) });
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, CourierSettlementBatchId = 1 },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var state = await repository.GetSplitPricingLockStateAsync(parentId);

        Assert.False(state.RevenueLocked);
        Assert.True(state.ShareLocked);
        Assert.NotNull(state.ShareLockReason);
        Assert.True(state.PerLegCostLocks[legA].Locked);
        Assert.Equal("Settled 12 Sep", state.PerLegCostLocks[legA].Reason);
        Assert.False(state.PerLegCostLocks[legB].Locked);
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_WorkedExample_ReturnsReconciledGridFigures()
    {
        const int parentId = 4071;
        const int legA = 40711;
        const int legB = 40712;

        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "KT4071V", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legA, UcjbNumber = "KT4071VA", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 1, UcjbCourierId = 1 },
            new TucJob { UcjbId = legB, UcjbNumber = "KT4071VB", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 2 });
        _context.TucCouriers.Add(new TucCourier
        {
            UccrId = 1, Code = "DRV1", UccrName = "Sam", UccrSurname = "Driver",
            Created = TestDates.Now, CreatedBy = "T", LastModified = TestDates.Now, LastModifiedBy = "T"
        });
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, parentId, null, "Base", 64.00m, 32.00m),
            CreatePricingBreakdown(2, parentId, null, "Base Fuel", 16.00m, 24.00m),
            CreatePricingBreakdown(3, parentId, null, "Items", 20.00m, 4.00m),
            CreatePricingBreakdown(4, parentId, null, "Items Fuel", 5.00m, 3.00m),
            CreatePricingBreakdown(5, parentId, null, "Congestion", 9.00m, 6.00m));
        _context.PricingBreakdownAllocations.AddRange(
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 80m, ChargeAmount = 51.20m, CostAmount = 25.60m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = 20m, ChargeAmount = 12.80m, CostAmount = 6.40m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 2, LegJobId = legA, SharePercent = 80m, ChargeAmount = 12.80m, CostAmount = 19.20m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 2, LegJobId = legB, SharePercent = 20m, ChargeAmount = 3.20m, CostAmount = 4.80m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 3, LegJobId = legA, SharePercent = 80m, ChargeAmount = 16.00m, CostAmount = 3.20m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 3, LegJobId = legB, SharePercent = 20m, ChargeAmount = 4.00m, CostAmount = 0.80m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 4, LegJobId = legA, SharePercent = 80m, ChargeAmount = 4.00m, CostAmount = 2.40m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 4, LegJobId = legB, SharePercent = 20m, ChargeAmount = 1.00m, CostAmount = 0.60m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 5, LegJobId = legA, SharePercent = 80m, ChargeAmount = 7.20m, CostAmount = 4.80m },
            new PricingBreakdownAllocation { ParentPricingBreakdownId = 5, LegJobId = legB, SharePercent = 20m, ChargeAmount = 1.80m, CostAmount = 1.20m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var dto = await repository.GetSplitPricingBreakdownAsync(parentId);

        Assert.NotNull(dto);
        Assert.Equal(114.00m, dto.TotalRevenue);
        Assert.Equal(69.00m, dto.TotalCost);
        Assert.Equal(45.00m, dto.GrossProfit);
        Assert.Equal(45.00m / 114.00m * 100m, dto.MarginPercent);
        Assert.Equal(5, dto.Items.Count);

        var legAResult = Assert.Single(dto.Legs, l => l.JobId == legA);
        Assert.Equal("KT4071VA", legAResult.JobNumber);
        Assert.Equal("Sam Driver", legAResult.DriverName);
        Assert.Equal(91.20m, legAResult.Revenue);
        Assert.Equal(55.20m, legAResult.Cost);
        Assert.False(legAResult.CostLocked);

        var baseItem = dto.Items.Single(i => i.Name == "Base");
        Assert.All(baseItem.Allocations, a => Assert.Equal(a.Cost, a.DerivedCost));

        var legBResult = Assert.Single(dto.Legs, l => l.JobId == legB);
        Assert.Equal("KT4071VB", legBResult.JobNumber);
        Assert.Null(legBResult.DriverName);
        Assert.Equal(22.80m, legBResult.Revenue);
        Assert.Equal(13.80m, legBResult.Cost);

        Assert.False(dto.Locks.RevenueLocked);
        Assert.False(dto.Locks.ShareLocked);
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_WithCostOverride_DerivedCostShowsWhatItReplaced()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m, costAmount: 40.00m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, CostOverride = 5.00m }]
        });

        var dto = await repository.GetSplitPricingBreakdownAsync(parentId);

        Assert.NotNull(dto);
        var item = Assert.Single(dto.Items);
        var legAAllocation = item.Allocations.Single(a => a.LegJobId == legA);
        var legBAllocation = item.Allocations.Single(a => a.LegJobId == legB);

        Assert.Equal(5.00m, legAAllocation.Cost);
        Assert.Equal(5.00m, legAAllocation.CostOverride);
        Assert.Equal(20.00m, legAAllocation.DerivedCost);

        Assert.Equal(20.00m, legBAllocation.Cost);
        Assert.Null(legBAllocation.CostOverride);
        Assert.Equal(20.00m, legBAllocation.DerivedCost);
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_NotASplitParent_ReturnsNull()
    {
        _context.TucJobs.Add(new TucJob { UcjbId = 1, UcjbNumber = "J1" });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        Assert.Null(await repository.GetSplitPricingBreakdownAsync(1));
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_SplitParentPredatingThisFeature_SynthesizesEqualSplit()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 1 },
            new TucJob { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 2 });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, parentId, null, "Base", 100.00m, 40.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var dto = await repository.GetSplitPricingBreakdownAsync(parentId);

        Assert.NotNull(dto);
        Assert.Equal(2, dto.Legs.Count);
        var item = Assert.Single(dto.Items);
        Assert.Equal(2, item.Allocations.Count);
        Assert.All(item.Allocations, a => Assert.Equal(50m, a.SharePercent));
        Assert.Equal(100.00m, item.Allocations.Sum(a => a.Revenue));
        Assert.Equal(40.00m, item.Allocations.Sum(a => a.Cost));

        _context.ChangeTracker.Clear();
        Assert.Empty(await _context.PricingBreakdownAllocations.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_SplitParentPredatingThisFeatureWithNoLiveLegs_ReturnsNull()
    {
        const int parentId = 100;
        const int legId = 101;
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legId, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, UcjbVoid = true });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, parentId, null, "Base", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        Assert.Null(await repository.GetSplitPricingBreakdownAsync(parentId));
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_ArchivedSplitParent_ReturnsLegsAwareBreakdown()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 1, UcjbCourierId = 1 },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 2 });
        _context.TucCouriers.Add(new TucCourier
        {
            UccrId = 1, Code = "DRV1", UccrName = "Sam", UccrSurname = "Driver",
            Created = TestDates.Now, CreatedBy = "T", LastModified = TestDates.Now, LastModifiedBy = "T"
        });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m, 40.00m));
        _context.PricingBreakdownAllocationArchives.AddRange(
            new PricingBreakdownAllocationArchive { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 80m, ChargeAmount = 80.00m, CostAmount = 32.00m },
            new PricingBreakdownAllocationArchive { ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = 20m, ChargeAmount = 20.00m, CostAmount = 8.00m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var dto = await repository.GetSplitPricingBreakdownAsync(parentId, isArchived: true);

        Assert.NotNull(dto);
        Assert.Equal(100.00m, dto.TotalRevenue);
        Assert.Equal(40.00m, dto.TotalCost);

        var legAResult = Assert.Single(dto.Legs, l => l.JobId == legA);
        Assert.Equal("J100A", legAResult.JobNumber);
        Assert.Equal("Sam Driver", legAResult.DriverName);
        Assert.Equal(80.00m, legAResult.Revenue);

        var legBResult = Assert.Single(dto.Legs, l => l.JobId == legB);
        Assert.Equal("J100B", legBResult.JobNumber);
        Assert.Null(legBResult.DriverName);
        Assert.Equal(20.00m, legBResult.Revenue);
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_ArchivedSplitParentPredatingThisFeature_SynthesizesEqualSplit()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 1 },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 2 });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m, 40.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        var dto = await repository.GetSplitPricingBreakdownAsync(parentId, isArchived: true);

        Assert.NotNull(dto);
        Assert.Equal(2, dto.Legs.Count);
        var item = Assert.Single(dto.Items);
        Assert.Equal(2, item.Allocations.Count);
        Assert.All(item.Allocations, a => Assert.Equal(50m, a.SharePercent));
        Assert.Equal(100.00m, item.Allocations.Sum(a => a.Revenue));
        Assert.Equal(40.00m, item.Allocations.Sum(a => a.Cost));
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_ArchivedSplitParentWithLegMissingAllocationRows_ShowsAllCurrentLegs()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 1 },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 2 });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m));
        // Only leg A has an allocation row — leg B is a coverage gap and, before the fix, was
        // invisible in the grid because legIds came from allocations.Select(...), not the real
        // current-family-membership query.
        _context.PricingBreakdownAllocationArchives.Add(
            new PricingBreakdownAllocationArchive { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 50m, ChargeAmount = 50.00m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var dto = await CreateRepository().GetSplitPricingBreakdownAsync(parentId, isArchived: true);

        Assert.NotNull(dto);
        Assert.Equal(2, dto.Legs.Count);
        Assert.Contains(dto.Legs, l => l.JobId == legA);
        Assert.Contains(dto.Legs, l => l.JobId == legB);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_RevenueEdit_ReDerivesBothLegsByShare()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m }]
        });

        _context.ChangeTracker.Clear();
        var legAJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var legBJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        Assert.Equal(120.00m, legAJob.UcjbAmount);
        Assert.Equal(80.00m, legBJob.UcjbAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_RecordsReasonRowOnLiveJourney()
    {
        SeedTwoLegSplitParent(100, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = 100,
            Reason = "Customer agreed price",
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m }]
        });

        _context.ChangeTracker.Clear();
        var parent = await _context.TucJobs.SingleAsync(j => j.UcjbId == 100, TestContext.Current.CancellationToken);
        var entry = Assert.Single(_context.JobDeliveryJourneys.Where(j => j.JobId == 100 && j.FieldName == "PricingChangeReason"));
        Assert.Equal("Customer agreed price", entry.Comments);
        Assert.Equal((parent.UcjbAmount ?? 0m).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), entry.NewValue);
        Assert.Empty(_context.JobDeliveryJourneyArchives.Where(j => j.JobId == 100));
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_NoEdits_RecordsNoReasonRow()
    {
        SeedTwoLegSplitParent(100, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = 100,
            Reason = "Customer agreed price"
        });

        _context.ChangeTracker.Clear();
        Assert.Empty(_context.JobDeliveryJourneys.Where(j => j.FieldName == "PricingChangeReason"));
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_RecordsReasonRowOnArchiveJourney()
    {
        SeedTwoLegArchivedSplitParent(100, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m, costAmount: 50.00m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = 100,
            IsArchived = true,
            Reason = "  Rebilled after dispute ",
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m }]
        });

        _context.ChangeTracker.Clear();
        var entry = Assert.Single(_context.JobDeliveryJourneyArchives.Where(j => j.JobId == 100 && j.FieldName == "PricingChangeReason"));
        Assert.Equal("Rebilled after dispute", entry.Comments);
        Assert.Empty(_context.JobDeliveryJourneys.Where(j => j.JobId == 100));
    }
    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ItemRevenueForAnotherJobsCharge_LeavesItAlone()
    {
        SeedTwoLegSplitParent(100, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        _context.TucJobs.Add(CreateJob(200, "OTHER"));
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(50, 200, null, "Theirs", 30.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = 100,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 50, Revenue = 0.01m, Name = "Hijacked" }]
        });

        await using var check = _db.CreateContext();
        var theirs = await check.PricingBreakdowns.SingleAsync(p => p.PricingBreakdownId == 50,
            TestContext.Current.CancellationToken);
        Assert.Equal(30.00m, theirs.ChargeAmount);
        Assert.Equal("Theirs", theirs.ChargeName);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_NameEdit_RenamesItem()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 100.00m, Name = "Freight" }]
        });

        _context.ChangeTracker.Clear();
        var item = await _context.PricingBreakdowns.FirstAsync(p => p.PricingBreakdownId == 1, TestContext.Current.CancellationToken);
        Assert.Equal("Freight", item.ChargeName);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_RenameAcrossFuelBoundary_ThrowsAndDoesNotApplyAnyEdit()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpdateSplitPricingBreakdownAsync(
            new UpdateSplitPricingBreakdownRequest
            {
                JobId = parentId,
                ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m, Name = "Base Fuel" }]
            }));

        _context.ChangeTracker.Clear();
        var item = await _context.PricingBreakdowns.FirstAsync(p => p.PricingBreakdownId == 1, TestContext.Current.CancellationToken);
        Assert.Equal("Base", item.ChargeName);
        Assert.Equal(100.00m, item.ChargeAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_CostOverride_AppliesAndSurvivesLaterShareChange()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m, costAmount: 40.00m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, CostOverride = 5.00m }]
        });

        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            Allocations =
            [
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, SharePercent = 70m },
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legB, SharePercent = 30m }
            ]
        });

        _context.ChangeTracker.Clear();
        var legAJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        Assert.Equal(5.00m, legAJob.CourierPayment);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ResetCostOverride_GoesBackToDerived()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m, costAmount: 40.00m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();
        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, CostOverride = 5.00m }]
        });

        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, ResetCostOverride = true }]
        });

        _context.ChangeTracker.Clear();
        var legAJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        Assert.Equal(20.00m, legAJob.CourierPayment);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_RevenueLockedOnInvoicedParent_Throws()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m);
        _context.TucJobArchives.Add(new TucJobArchive { UcjbId = parentId, UcjbNumber = "ARCH100", ParentId = parentId, UcjbInvoiceNo = 1, Invoice = RealInvoice(1) });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateSplitPricingBreakdownAsync(
            new UpdateSplitPricingBreakdownRequest
            {
                JobId = parentId,
                ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m }]
            }));
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_LegCostLocked_ThrowsForThatLegOnly()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m, costAmount: 40.00m);
        _context.CourierSettlementBatches.Add(new CourierSettlementBatch { Id = 1, Created = new DateTime(2026, 9, 12) });
        _context.TucJobArchives.Add(new TucJobArchive { UcjbId = legA, UcjbNumber = "ARCH101", ParentId = parentId, CourierSettlementBatchId = 1 });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateSplitPricingBreakdownAsync(
            new UpdateSplitPricingBreakdownRequest
            {
                JobId = parentId,
                Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, CostOverride = 5.00m }]
            }));

        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legB, CostOverride = 9.00m }]
        });

        _context.ChangeTracker.Clear();
        var legBJob = await _context.TucJobs.FirstAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        Assert.Equal(9.00m, legBJob.CourierPayment);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ShareDoesNotSumTo100_ThrowsArgumentException()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpdateSplitPricingBreakdownAsync(
            new UpdateSplitPricingBreakdownRequest
            {
                JobId = parentId,
                Allocations =
                [
                    new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, SharePercent = 70m },
                    new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legB, SharePercent = 40m }
                ]
            }));
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_NotASplitParent_Throws()
    {
        _context.TucJobs.Add(new TucJob { UcjbId = 1, UcjbNumber = "J1" });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = CreateRepository();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateSplitPricingBreakdownAsync(
            new UpdateSplitPricingBreakdownRequest
            {
                JobId = 1,
                ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 10m }]
            }));
    }

    [Fact]
    public async Task GetSplitPricingBreakdownAsync_ArchivedSplitParent_FlagsDtoAsArchived()
    {
        SeedTwoLegArchivedSplitParent(100, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var dto = await CreateRepository().GetSplitPricingBreakdownAsync(100, isArchived: true);

        Assert.NotNull(dto);
        Assert.True(dto.IsArchived);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedNotInvoicedOrSettled_RevenueEditReDerivesArchivedLegs()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegArchivedSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 60m, shareB: 40m, costAmount: 50.00m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m, Name = "Base Rate" }]
        });

        _context.ChangeTracker.Clear();
        var item = await _context.PricingBreakdownArchives.SingleAsync(p => p.PricingBreakdownId == 1, TestContext.Current.CancellationToken);
        Assert.Equal(200.00m, item.ChargeAmount);
        Assert.Equal("Base Rate", item.ChargeName);
        var legAJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var legBJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        Assert.Equal(120.00m, legAJob.UcjbAmount);
        Assert.Equal(80.00m, legBJob.UcjbAmount);
        Assert.Equal(30.00m, legAJob.CourierPayment);
        Assert.Equal(20.00m, legBJob.CourierPayment);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedNotInvoicedOrSettled_ShareAndCostOverrideApplied()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegArchivedSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m, costAmount: 40.00m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            Allocations =
            [
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, SharePercent = 70m, CostOverride = 25.00m },
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legB, SharePercent = 30m }
            ]
        });

        _context.ChangeTracker.Clear();
        var rows = await _context.PricingBreakdownAllocationArchives.ToListAsync(TestContext.Current.CancellationToken);
        var rowA = Assert.Single(rows, r => r.LegJobId == legA);
        var rowB = Assert.Single(rows, r => r.LegJobId == legB);
        Assert.Equal(70.00m, rowA.ChargeAmount);
        Assert.Equal(25.00m, rowA.CostAmount);
        Assert.Equal(30.00m, rowB.ChargeAmount);
        Assert.Equal(12.00m, rowB.CostAmount);
        var legAJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        Assert.Equal(70.00m, legAJob.UcjbAmount);
        Assert.Equal(25.00m, legAJob.CourierPayment);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedParentInvoiced_RejectsRevenueEdit()
    {
        const int parentId = 100;
        SeedTwoLegArchivedSplitParent(parentId, 101, 102, itemAmount: 100.00m, shareA: 50m, shareB: 50m, parentInvoiceNo: 555);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateRepository().UpdateSplitPricingBreakdownAsync(
            new UpdateSplitPricingBreakdownRequest
            {
                JobId = parentId,
                IsArchived = true,
                ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m }]
            }));

        _context.ChangeTracker.Clear();
        var item = await _context.PricingBreakdownArchives.SingleAsync(p => p.PricingBreakdownId == 1, TestContext.Current.CancellationToken);
        Assert.Equal(100.00m, item.ChargeAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedOneLegSettled_RejectsThatLegsCostButAllowsTheOther()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.CourierSettlementBatches.Add(new CourierSettlementBatch { Id = 1, Created = new DateTime(2026, 9, 12) });
        SeedTwoLegArchivedSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m, costAmount: 40.00m, legASettlementBatchId: 1);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var repository = CreateRepository();

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateSplitPricingBreakdownAsync(
            new UpdateSplitPricingBreakdownRequest
            {
                JobId = parentId,
                IsArchived = true,
                Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, CostOverride = 5.00m }]
            }));

        await repository.UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            Allocations = [new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legB, CostOverride = 15.00m }]
        });

        _context.ChangeTracker.Clear();
        var legBJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        Assert.Equal(15.00m, legBJob.CourierPayment);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedSplitPredatingAllocations_SeedsEqualSplitAndSucceeds()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m }]
        });

        _context.ChangeTracker.Clear();
        var rows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == 1)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(50m, r.SharePercent));
        Assert.All(rows, r => Assert.Equal(100.00m, r.ChargeAmount));

        var legAJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var legBJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        Assert.Equal(100.00m, legAJob.UcjbAmount);
        Assert.Equal(100.00m, legBJob.UcjbAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedSplitPartialAllocationCoverage_SeedsGapsPreservesExisting()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 1 },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 2 });
        _context.PricingBreakdownArchives.AddRange(
            CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m),
            CreatePricingBreakdownArchive(2, parentId, "Fuel", 20.00m));
        // Only item 1 / leg A has a row — leg B (any item) and item 2 (any leg) are coverage gaps,
        // exactly the "split on 2026-09-24, archived with an incomplete allocation copy" shape.
        _context.PricingBreakdownAllocationArchives.Add(
            new PricingBreakdownAllocationArchive { ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = 70m, ChargeAmount = 70.00m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 2, Revenue = 30.00m }]
        });

        _context.ChangeTracker.Clear();
        var item1Rows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == 1).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, item1Rows.Count);
        Assert.Equal(70m, item1Rows.Single(r => r.LegJobId == legA).SharePercent); // preserved, not clobbered
        Assert.Contains(item1Rows, r => r.LegJobId == legB); // gap seeded

        var item2Rows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == 2).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, item2Rows.Count); // item 2 had no rows at all — both legs seeded
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ShareEditOnUnseededArchivedLeg_IsAppliedNotSilentlyDropped()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, UcjbAmount = 60.00m },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, UcjbAmount = 40.00m });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m));
        // Zero allocation rows to start — before the fix, an Allocations edit targeting a leg with
        // no existing row was silently skipped, and the trailing rewrite seeded a fallback share
        // instead of the value actually requested.
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            Allocations =
            [
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, SharePercent = 55m },
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legB, SharePercent = 45m }
            ]
        });

        _context.ChangeTracker.Clear();
        var rows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == 1).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(55m, rows.Single(r => r.LegJobId == legA).SharePercent);
        Assert.Equal(45m, rows.Single(r => r.LegJobId == legB).SharePercent);
        Assert.Equal(55.00m, rows.Single(r => r.LegJobId == legA).ChargeAmount);
        Assert.Equal(45.00m, rows.Single(r => r.LegJobId == legB).ChargeAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedSplitPredatingAllocations_SeedsFromLegAmountRatioNotEqualSplit()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            // Legs already carry their original mileage-based split via their own UcjbAmount.
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, UcjbAmount = 60.00m },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, UcjbAmount = 40.00m });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        // A revenue-only edit (no explicit Allocations) still has to seed the gap implicitly, via
        // the trailing rewrite — this must not flatten the legs' real 60/40 split to 50/50.
        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 100.00m }]
        });

        _context.ChangeTracker.Clear();
        var rows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == 1).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(60m, rows.Single(r => r.LegJobId == legA).SharePercent);
        Assert.Equal(40m, rows.Single(r => r.LegJobId == legB).SharePercent);
        Assert.Equal(60.00m, rows.Single(r => r.LegJobId == legA).ChargeAmount);
        Assert.Equal(40.00m, rows.Single(r => r.LegJobId == legB).ChargeAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedWithInvoiceNoZero_RevenueAndShareEditsSave()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegArchivedSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 50m, shareB: 50m, parentInvoiceNo: 0);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 200.00m }],
            Allocations =
            [
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legA, SharePercent = 60m },
                new SplitPricingAllocationUpdate { PricingBreakdownId = 1, LegJobId = legB, SharePercent = 40m }
            ]
        });

        _context.ChangeTracker.Clear();
        var legAJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var parent = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        Assert.Equal(120.00m, legAJob.UcjbAmount);
        Assert.Equal(200.00m, parent.UcjbAmount);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_ArchivedSplitWithInvoiceNoZero_Adds()
    {
        const int parentId = 100;
        SeedTwoLegArchivedSplitParent(parentId, 101, 102, itemAmount: 100.00m, shareA: 50m, shareB: 50m, parentInvoiceNo: 0);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Waiting", Amount = 20.00m, ChildJobId = parentId, IsArchived = true },
            isArchived: true);

        _context.ChangeTracker.Clear();
        Assert.Equal(2, await _context.PricingBreakdownArchives.CountAsync(TestContext.Current.CancellationToken));
    }

    private static TucInvoiceNo RealInvoice(int id) => new()
    {
        UcinId = id, UcinDate = TestDates.Now, UcinClientId = 1, ProcessId = 1
    };

    private void SeedTwoLegArchivedSplitParent(
        int parentId, int legA, int legB, decimal itemAmount, decimal shareA, decimal shareB,
        decimal? costAmount = null, int? parentInvoiceNo = null, int? legASettlementBatchId = null)
    {
        _context.TucJobArchives.AddRange(
            new TucJobArchive
            {
                UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, UcjbInvoiceNo = parentInvoiceNo,
                Invoice = parentInvoiceNo is > 0 ? RealInvoice(parentInvoiceNo.Value) : null,
                JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent
            },
            new TucJobArchive
            {
                UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, CourierSettlementBatchId = legASettlementBatchId,
                JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 1
            },
            new TucJobArchive
            {
                UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId,
                JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild, Sequence = 2
            });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", itemAmount, costAmount));
        _context.PricingBreakdownAllocationArchives.AddRange(
            new PricingBreakdownAllocationArchive
            {
                ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = shareA,
                ChargeAmount = itemAmount * shareA / 100m, CostAmount = costAmount * shareA / 100m
            },
            new PricingBreakdownAllocationArchive
            {
                ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = shareB,
                ChargeAmount = itemAmount * shareB / 100m, CostAmount = costAmount * shareB / 100m
            });
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedRevenueEdit_UpdatesParentAmount()
    {
        const int parentId = 100;
        SeedTwoLegArchivedSplitParent(parentId, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 150.00m }]
        });

        _context.ChangeTracker.Clear();
        var parent = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        Assert.Equal(150.00m, parent.UcjbAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_LiveRevenueEdit_UpdatesParentAmount()
    {
        const int parentId = 100;
        SeedTwoLegSplitParent(parentId, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 150.00m }]
        });

        _context.ChangeTracker.Clear();
        var parent = await _context.TucJobs.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        Assert.Equal(150.00m, parent.UcjbAmount);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_LiveSplitParent_UpdatesParentAmount()
    {
        const int parentId = 100;
        SeedTwoLegSplitParent(parentId, 101, 102, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Waiting", Amount = 20.00m, ChildJobId = parentId });

        _context.ChangeTracker.Clear();
        var parent = await _context.TucJobs.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        Assert.Equal(120.00m, parent.UcjbAmount);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_ArchivedSplitParent_SeedsLegRowsAndUpdatesAmounts()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegArchivedSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var newItemId = await CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Waiting", Amount = 20.00m, ChildJobId = parentId, IsArchived = true },
            isArchived: true);

        _context.ChangeTracker.Clear();
        var newRows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == newItemId)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(60m, Assert.Single(newRows, r => r.LegJobId == legA).SharePercent);
        Assert.Equal(40m, Assert.Single(newRows, r => r.LegJobId == legB).SharePercent);

        var legAJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var legBJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legB, TestContext.Current.CancellationToken);
        var parent = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        Assert.Equal(72.00m, legAJob.UcjbAmount);
        Assert.Equal(48.00m, legBJob.UcjbAmount);
        Assert.Equal(120.00m, parent.UcjbAmount);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_ArchivedSplitParentPredatingAllocations_UsesSplitAwareRewrite()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        _context.TucJobArchives.AddRange(
            new TucJobArchive { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJobArchive { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild },
            new TucJobArchive { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(1, parentId, "Base", 100.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var newItemId = await CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Waiting", Amount = 20.00m, ChildJobId = parentId, IsArchived = true },
            isArchived: true);

        _context.ChangeTracker.Clear();
        // Before the fix, a parent with zero allocation rows was treated as not "editable",
        // so the add fell back to a flat sum with no per-leg rows created at all.
        var newItemRows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == newItemId).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, newItemRows.Count);
        Assert.All(newItemRows, r => Assert.Equal(50m, r.SharePercent));

        var baseItemRows = await _context.PricingBreakdownAllocationArchives
            .Where(a => a.ParentPricingBreakdownId == 1).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, baseItemRows.Count);
    }

    [Fact]
    public async Task AddJobPriceBreakdownAsync_ArchivedSplitParentInvoiced_RejectsAndAddsNothing()
    {
        const int parentId = 100;
        SeedTwoLegArchivedSplitParent(parentId, 101, 102, itemAmount: 100.00m, shareA: 50m, shareB: 50m, parentInvoiceNo: 555);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateRepository().AddJobPriceBreakdownAsync(
            new ChargeViewModel { Name = "Waiting", Amount = 20.00m, ChildJobId = parentId, IsArchived = true },
            isArchived: true));

        _context.ChangeTracker.Clear();
        Assert.Equal(1, await _context.PricingBreakdownArchives.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeleteJobPriceBreakdownAsync_ArchivedSplitParent_RemovesLegRowsAndUpdatesAmounts()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegArchivedSplitParent(parentId, legA, legB, itemAmount: 100.00m, shareA: 60m, shareB: 40m);
        _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(2, parentId, "Waiting", 20.00m));
        _context.PricingBreakdownAllocationArchives.AddRange(
            new PricingBreakdownAllocationArchive { ParentPricingBreakdownId = 2, LegJobId = legA, SharePercent = 50m, ChargeAmount = 10.00m },
            new PricingBreakdownAllocationArchive { ParentPricingBreakdownId = 2, LegJobId = legB, SharePercent = 50m, ChargeAmount = 10.00m });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().DeleteJobPriceBreakdownAsync(2, 100, isArchived: true);

        _context.ChangeTracker.Clear();
        Assert.False(await _context.PricingBreakdownAllocationArchives
            .AnyAsync(a => a.ParentPricingBreakdownId == 2, TestContext.Current.CancellationToken));
        var legAJob = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == legA, TestContext.Current.CancellationToken);
        var parent = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        Assert.Equal(60.00m, legAJob.UcjbAmount);
        Assert.Equal(100.00m, parent.UcjbAmount);
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_LiveRevenueEditWithUnevenShares_LegsStillSumToParent()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegSplitParent(parentId, legA, legB, itemAmount: 90.00m, shareA: 33.333333m, shareB: 66.666667m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 100.01m }]
        });

        _context.ChangeTracker.Clear();
        var parent = await _context.TucJobs.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        var legAmounts = await _context.TucJobs
            .Where(j => j.UcjbId == legA || j.UcjbId == legB)
            .Select(j => j.UcjbAmount ?? 0m)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(100.01m, parent.UcjbAmount);
        Assert.Equal(parent.UcjbAmount, legAmounts.Sum());
    }

    [Fact]
    public async Task UpdateSplitPricingBreakdownAsync_ArchivedRevenueEditWithUnevenShares_LegsStillSumToParent()
    {
        const int parentId = 100;
        const int legA = 101;
        const int legB = 102;
        SeedTwoLegArchivedSplitParent(parentId, legA, legB, itemAmount: 90.00m, shareA: 33.333333m, shareB: 66.666667m);
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository().UpdateSplitPricingBreakdownAsync(new UpdateSplitPricingBreakdownRequest
        {
            JobId = parentId,
            IsArchived = true,
            ItemRevenues = [new SplitPricingItemRevenueUpdate { PricingBreakdownId = 1, Revenue = 100.01m }]
        });

        _context.ChangeTracker.Clear();
        var parent = await _context.TucJobArchives.SingleAsync(j => j.UcjbId == parentId, TestContext.Current.CancellationToken);
        var legAmounts = await _context.TucJobArchives
            .Where(j => j.UcjbId == legA || j.UcjbId == legB)
            .Select(j => j.UcjbAmount ?? 0m)
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(100.01m, parent.UcjbAmount);
        Assert.Equal(parent.UcjbAmount, legAmounts.Sum());
    }

    private void SeedTwoLegSplitParent(
        int parentId, int legA, int legB, decimal itemAmount, decimal shareA, decimal shareB, decimal? costAmount = null)
    {
        _context.TucJobs.AddRange(
            new TucJob { UcjbId = parentId, UcjbNumber = "J100", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitParent },
            new TucJob { UcjbId = legA, UcjbNumber = "J100A", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild },
            new TucJob { UcjbId = legB, UcjbNumber = "J100B", ParentId = parentId, JobRelationshipTypeId = (int)JobRelationshipTypes.SplitChild });
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(1, parentId, null, "Base", itemAmount, costAmount));
        _context.PricingBreakdownAllocations.AddRange(
            new PricingBreakdownAllocation
            {
                ParentPricingBreakdownId = 1, LegJobId = legA, SharePercent = shareA,
                ChargeAmount = itemAmount * shareA / 100m, CostAmount = costAmount * shareA / 100m
            },
            new PricingBreakdownAllocation
            {
                ParentPricingBreakdownId = 1, LegJobId = legB, SharePercent = shareB,
                ChargeAmount = itemAmount * shareB / 100m, CostAmount = costAmount * shareB / 100m
            });
    }

    private static TucJobBooking CreatePrebookJob(int id, string jobNumber) => new()
    {
        UcbkId = id,
        UcbkJobNumber = jobNumber
    };

    // ---- A charge is only reachable through the job it belongs to ---------------------

    private JobRepository CreateCustomerScopedRepository(int clientId)
    {
        var provider = Substitute.For<IScopeProvider>();
        provider.Scope.Returns(new ScopeContext(ClientTypeId: (int)ClientType.Customer, ClientId: clientId, NpAgentId: null));
        return new JobRepository(
            SqliteTestDatabase.CreateFactoryMock(new DespatchContext(_db.Options, provider)),
            _tenantInfoServiceMock, _clock, _clearListEnvelopeServiceMock, _createJobServiceMock,
            Substitute.For<ICourierRepository>(), Substitute.For<ISuburbResolver>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateJobPriceBreakdownAsync_ChargeOnAnotherJob_LeavesItAlone(bool isArchived)
    {
        if (isArchived)
        {
            _context.TucJobArchives.AddRange(CreateArchivedJob(100, "A"), CreateArchivedJob(200, "B"));
            _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(2, 200, "Theirs", 50.00m));
        }
        else
        {
            _context.TucJobs.AddRange(CreateJob(100, "A"), CreateJob(200, "B"));
            _context.PricingBreakdowns.Add(CreatePricingBreakdown(2, 200, null, "Theirs", 50.00m));
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var updated = await CreateRepository().UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 2, JobId = 100, Name = "Hijacked", Amount = 0.01m }, isArchived);

        Assert.False(updated);
        await using var check = _db.CreateContext();
        var name = isArchived
            ? (await check.PricingBreakdownArchives.SingleAsync(TestContext.Current.CancellationToken)).ChargeName
            : (await check.PricingBreakdowns.SingleAsync(TestContext.Current.CancellationToken)).ChargeName;
        Assert.Equal("Theirs", name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteJobPriceBreakdownAsync_ChargeOnAnotherJob_LeavesItAlone(bool isArchived)
    {
        if (isArchived)
        {
            _context.TucJobArchives.AddRange(CreateArchivedJob(100, "A"), CreateArchivedJob(200, "B"));
            _context.PricingBreakdownArchives.Add(CreatePricingBreakdownArchive(2, 200, "Theirs", 50.00m));
        }
        else
        {
            _context.TucJobs.AddRange(CreateJob(100, "A"), CreateJob(200, "B"));
            _context.PricingBreakdowns.Add(CreatePricingBreakdown(2, 200, null, "Theirs", 50.00m));
        }

        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var deleted = await CreateRepository().DeleteJobPriceBreakdownAsync(2, 100, isArchived);

        Assert.False(deleted);
        await using var check = _db.CreateContext();
        var remaining = isArchived
            ? await check.PricingBreakdownArchives.CountAsync(TestContext.Current.CancellationToken)
            : await check.PricingBreakdowns.CountAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, remaining);
    }

    [Fact]
    public async Task PriceBreakdownWrites_OwnJob_SplitLegAndStaffPrebook_StillWork()
    {
        _context.TucJobs.AddRange(CreateJob(100, "A"), CreateJob(101, "LEG"));
        _context.PricingBreakdowns.AddRange(
            CreatePricingBreakdown(1, 100, null, "Own", 10.00m),
            CreatePricingBreakdown(2, 100, null, "Leg line", 20.00m, childJobId: 101),
            CreatePricingBreakdown(3, null, 500, "Prebook", 30.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var repository = CreateRepository();

        Assert.True(await repository.UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 1, JobId = 100, Name = "Own", Amount = 11.00m }));
        Assert.True(await repository.UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 2, JobId = 101, Name = "Leg line", Amount = 21.00m }));
        Assert.True(await repository.UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 3, PrebookJobId = 500, Name = "Prebook", Amount = 31.00m }));
        Assert.True(await repository.DeleteJobPriceBreakdownAsync(3, 500));
    }

    [Fact]
    public async Task PriceBreakdownWrites_Customer_CannotReachAPrebookChargeThroughAJobIdItOwns()
    {
        // tblJob and tucJobBooking ids share one integer space, so a customer who owns job 500 must
        // not reach the prebook charge of booking 500.
        _context.PricingBreakdowns.Add(CreatePricingBreakdown(3, null, 500, "Someone's prebook", 30.00m));
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var repository = CreateCustomerScopedRepository(clientId: 10);

        Assert.False(await repository.UpdateJobPriceBreakdownAsync(
            new ChargeViewModel { ChargeId = 3, JobId = 500, Name = "x", Amount = 0m }));
        Assert.False(await repository.DeleteJobPriceBreakdownAsync(3, 500));

        await using var check = _db.CreateContext();
        Assert.Equal(30.00m, (await check.PricingBreakdowns.SingleAsync(TestContext.Current.CancellationToken)).ChargeAmount);
    }

    private static PricingBreakdown CreatePricingBreakdown(int id, int? jobId, int? prebookJobId, string name, decimal amount, decimal? costAmount = null, int? childJobId = null) => new()
    {
        PricingBreakdownId = id,
        JobId = jobId,
        PrebookJobId = prebookJobId,
        ChargeName = name,
        ChargeAmount = amount,
        CostAmount = costAmount,
        ChildJobId = childJobId
    };

    /// <summary>A split parent — ParentId points at itself, so it resolves as its own effective job.</summary>
    private static TucJob CreateSplitParent(int id, string jobNumber) => new()
    {
        UcjbId = id,
        UcjbNumber = jobNumber,
        ParentId = id,
        RootParentId = id
    };

    private static TucJob CreateSplitLeg(int id, string jobNumber, int parentId) => new()
    {
        UcjbId = id,
        UcjbNumber = jobNumber,
        ParentId = parentId,
        RootParentId = parentId
    };

    private static PricingBreakdownArchive CreatePricingBreakdownArchive(
        int id, int? jobId, string name, decimal amount, decimal? costAmount = null, int? childJobId = null) => new()
    {
        PricingBreakdownId = id,
        JobId = jobId,
        ChargeName = name,
        ChargeAmount = amount,
        CostAmount = costAmount,
        ChildJobId = childJobId
    };

}
