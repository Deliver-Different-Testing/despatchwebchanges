using DespatchWeb.Models.Dto;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;

namespace DespatchWeb.Tests.Repositories;

public class JobRepositoryLinkedStopsTests : JobRepositoryTestBase
{
    private const int StopRelationship = 13;

    public JobRepositoryLinkedStopsTests() : base(1)
    {
    }

    [Fact]
    public async Task GetLinkedStopsAsync_ListsLiveStopsInCreationOrderAndSkipsVoidedAndOtherLinks()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.AddRange(
                Job(1),
                Job(3, parentId: 1, relationship: StopRelationship, address: "3 Third St"),
                Job(2, parentId: 1, relationship: StopRelationship, address: "2 Second St"),
                Job(4, parentId: 1, relationship: StopRelationship, voided: true),
                Job(5, parentId: 1, relationship: 4),
                Job(6, parentId: 99, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1);

        Assert.Equal([2, 3], stops.Select(s => s.JobId));
        Assert.Equal([1, 2], stops.Select(s => s.StopNumber));
        Assert.Equal("2 Second St", stops[0].Address);
        Assert.Equal("JOB-002", stops[0].JobNumber);
    }

    [Fact]
    public async Task GetLinkedStopsAsync_NoStops_ReturnsEmpty()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.Add(Job(1));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Empty(await CreateRepository().GetLinkedStopsAsync(1));
    }

    [Fact]
    public async Task GetLinkedStopsAsync_Archived_ReadsTheArchiveTables()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobArchives.AddRange(
                ArchivedJob(1),
                ArchivedJob(2, parentId: 1, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1, true);

        Assert.Single(stops);
        Assert.Equal(2, stops[0].JobId);
    }

    [Fact]
    public async Task GetLinkedStopsAsync_CarriesEachStopsDeliveryCoordinates()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.AddRange(
                Job(1),
                Job(2, parentId: 1, relationship: StopRelationship, lat: -36.5m, lng: 174.5m));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1);

        Assert.Equal(-36.5m, stops.Single().DeliveryLatitude);
        Assert.Equal(174.5m, stops.Single().DeliveryLongitude);
    }

    [Fact]
    public async Task GetLinkedStopsAsync_ReadsTheStoredMilesAndWhetherTheyAreManual()
    {
        await using (var context = _db.CreateContext())
        {
            var defaultStop = Job(2, parentId: 1, relationship: StopRelationship);
            defaultStop.TotalDistance = 12m;
            var manualStop = Job(3, parentId: 1, relationship: StopRelationship);
            manualStop.TotalDistance = 7m;
            manualStop.TotalDistanceIsManual = true;
            context.TucJobs.AddRange(Job(1), defaultStop, manualStop, Job(4, parentId: 1, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1);

        Assert.Equal((12m, false), (stops[0].MilesAdded, stops[0].MilesAreManual));
        Assert.Equal((7m, true), (stops[1].MilesAdded, stops[1].MilesAreManual));
        Assert.Null(stops[2].MilesAdded);
    }

    [Fact]
    public async Task SetLinkedStopDefaultMilesAsync_StoresMilesAndRouteKeyButNeverOverwritesManualMiles()
    {
        await using (var context = _db.CreateContext())
        {
            var manualStop = Job(3, parentId: 1, relationship: StopRelationship);
            manualStop.TotalDistance = 7m;
            manualStop.TotalDistanceIsManual = true;
            context.TucJobs.AddRange(Job(1), Job(2, parentId: 1, relationship: StopRelationship), manualStop);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();
        await repository.SetLinkedStopDefaultMilesAsync(2, 12, "key-2");
        await repository.SetLinkedStopDefaultMilesAsync(3, 12, "key-3");

        await using var check = _db.CreateContext();
        var stored = check.TucJobs.Single(j => j.UcjbId == 2);
        Assert.Equal((12m, "key-2", false), (stored.TotalDistance, stored.TotalDistanceRouteKey, stored.TotalDistanceIsManual));
        var manual = check.TucJobs.Single(j => j.UcjbId == 3);
        Assert.Equal((7m, null), (manual.TotalDistance, manual.TotalDistanceRouteKey));
    }

    [Fact]
    public async Task GetRouteCoordinatesAsync_ReturnsTheJobsPickupAndDeliveryPositions()
    {
        await using (var context = _db.CreateContext())
        {
            var job = Job(1, lat: -37m, lng: 175m);
            job.PickUpLatitude = -36m;
            job.PickUpLongitude = 174m;
            context.TucJobs.Add(job);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var coordinates = await CreateRepository().GetRouteCoordinatesAsync(1);

        Assert.Equal(new JobCoordinates(-37m, 175m), coordinates.Delivery);
        Assert.Equal(new JobCoordinates(-36m, 174m), coordinates.Pickup);
    }

    [Fact]
    public async Task GetLinkedStopsAsync_ReadsBaseMilesFuelAndTotalFromTheStoredBreakdownLines()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.AddRange(Job(1), Job(2, parentId: 1, relationship: StopRelationship), Job(3, parentId: 1, relationship: StopRelationship));
            context.PricingBreakdowns.AddRange(
                Line(2, "Extra Stop", 37.5m), Line(2, "Stop Miles (12.5 mi)", 24.38m),
                Line(2, "Extra Stop Fuel", 3m), Line(2, "Stop Miles Fuel", 2m));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1);

        Assert.Equal((37.5m, 24.38m, 5m, 66.88m), (stops[0].BaseAmount, stops[0].MilesAmount, stops[0].FuelAmount, stops[0].TotalAmount));
        Assert.Null(stops[1].TotalAmount);
    }

    [Fact]
    public async Task SetStopMilesAsync_BilledMiles_StoresThemAsManualWithTheReasonAndReturnsTheParent()
    {
        await using (var context = _db.CreateContext())
        {
            var stop = Job(2, parentId: 1, relationship: StopRelationship);
            stop.TotalDistance = 4m;
            stop.TotalDistanceRouteKey = "key";
            context.TucJobs.AddRange(Job(1), stop);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var parentId = await CreateRepository().SetStopMilesAsync(2, 7.25m, false, "Customer agreed");

        Assert.Equal(1, parentId);
        await using var check = _db.CreateContext();
        var stored = check.TucJobs.Single(j => j.UcjbId == 2);
        Assert.Equal((7.25m, true, null), (stored.TotalDistance, stored.TotalDistanceIsManual, stored.TotalDistanceRouteKey));
        var journey = check.JobDeliveryJourneys.Single(j => j.JobId == 2);
        Assert.Equal(("StopMiles", "Customer agreed"), (journey.FieldName, journey.Comments));
    }

    [Fact]
    public async Task SetStopMilesAsync_DriverPayMiles_ChangesOnlyTheDriverPayMiles()
    {
        await using (var context = _db.CreateContext())
        {
            var stop = Job(2, parentId: 1, relationship: StopRelationship);
            stop.TotalDistance = 4m;
            context.TucJobs.AddRange(Job(1), stop);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().SetStopMilesAsync(2, 2.5m, true, "Driver cut through");

        await using var check = _db.CreateContext();
        var stored = check.TucJobs.Single(j => j.UcjbId == 2);
        Assert.Equal((4m, false, 2.5m), (stored.TotalDistance, stored.TotalDistanceIsManual, stored.DriverPayDistance));
        Assert.Equal("StopDriverPayMiles", check.JobDeliveryJourneys.Single(j => j.JobId == 2).FieldName);
    }

    [Fact]
    public async Task SetStopMilesAsync_RevertDriverPayMiles_ClearsItToFollowTheBilledMiles()
    {
        await using (var context = _db.CreateContext())
        {
            var stop = Job(2, parentId: 1, relationship: StopRelationship);
            stop.DriverPayDistance = 2.5m;
            context.TucJobs.AddRange(Job(1), stop);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().SetStopMilesAsync(2, null, true, "Back to default");

        await using var check = _db.CreateContext();
        Assert.Null(check.TucJobs.Single(j => j.UcjbId == 2).DriverPayDistance);
    }

    [Fact]
    public async Task SetStopMilesAsync_JobThatIsNotALiveStop_Throws()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.Add(Job(1));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateRepository().SetStopMilesAsync(1, 5m, false, "Not a stop"));
    }

    private static PricingBreakdown Line(int jobId, string name, decimal charge) =>
        new() { JobId = jobId, ChargeName = name, ChargeAmount = charge, CostAmount = 0m, Total = charge };

    [Fact]
    public async Task GetLinkedStopsAsync_AStopWithAHandAddedLine_IsFlaggedAsHavingACustomBreakdown()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.AddRange(Job(1), Job(2, parentId: 1, relationship: StopRelationship), Job(3, parentId: 1, relationship: StopRelationship));
            context.PricingBreakdowns.AddRange(
                Line(2, "Extra Stop", 37.5m), Line(2, "Stop Miles (12 mi)", 23.4m),
                Line(3, "Extra Stop", 37.5m), Line(3, "Waiting time", 10m));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1);

        Assert.False(stops[0].HasCustomBreakdown);
        Assert.True(stops[1].HasCustomBreakdown);
    }

    [Fact]
    public async Task SetLinkedStopChargesAsync_StoresTheChargeFuelAndDriverPayButKeepsAnOverriddenCourierPayment()
    {
        await using (var context = _db.CreateContext())
        {
            var overridden = Job(3, parentId: 1, relationship: StopRelationship);
            overridden.CourierPayment = 99m;
            overridden.CourierPaymentManualOverride = true;
            context.TucJobs.AddRange(Job(1), Job(2, parentId: 1, relationship: StopRelationship), overridden);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();
        await repository.SetLinkedStopChargesAsync(2, 60.9m, 15.22m, 30m, 7.5m);
        await repository.SetLinkedStopChargesAsync(3, 60.9m, 15.22m, 30m, 7.5m);

        await using var check = _db.CreateContext();
        var stored = check.TucJobs.Single(j => j.UcjbId == 2);
        Assert.Equal((60.9m, 15.22m, 30m, 7.5m), (stored.UcjbAmount, stored.FuelSurchargeAmount, stored.CourierPayment, stored.CourierFuel));
        var kept = check.TucJobs.Single(j => j.UcjbId == 3);
        Assert.Equal((60.9m, 15.22m, 99m), (kept.UcjbAmount, kept.FuelSurchargeAmount, kept.CourierPayment));
    }

    private static TucJob Job(int id, int? parentId = null, int? relationship = null, bool voided = false,
        string? address = null, decimal? lat = null, decimal? lng = null) =>
        new()
        {
            DeliveryLatitude = lat,
            DeliveryLongitude = lng,
            UcjbId = id,
            UcjbNumber = $"JOB-{id:D3}",
            UcjbDate = TestDates.Now.Date,
            UcjbTime = TestDates.Now.Date.AddHours(9),
            UcjbStatus = voided ? (int)JobStatus.Void : (int)JobStatus.New,
            UcjbVoid = voided,
            UcjbToAddr = address,
            ParentId = parentId,
            JobRelationshipTypeId = relationship
        };

    private static TucJobArchive ArchivedJob(int id, int? parentId = null, int? relationship = null) =>
        new()
        {
            UcjbId = id,
            UcjbNumber = $"JOB-{id:D3}",
            UcjbDate = TestDates.Now.Date,
            UcjbTime = TestDates.Now.Date.AddHours(9),
            UcjbStatus = (int)JobStatus.New,
            ParentId = parentId,
            JobRelationshipTypeId = relationship
        };
}
