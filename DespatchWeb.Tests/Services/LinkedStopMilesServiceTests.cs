using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using DespatchWeb.Services;
using NSubstitute;

namespace DespatchWeb.Tests.Services;

public class LinkedStopMilesServiceTests
{
    private static readonly JobRouteCoordinates Parent = new(new JobCoordinates(1m, 1m), new JobCoordinates(9m, 9m));

    private readonly IJobQueryRepository _query = Substitute.For<IJobQueryRepository>();
    private readonly IJobCommandRepository _command = Substitute.For<IJobCommandRepository>();
    private readonly IRateJobService _rate = Substitute.For<IRateJobService>();
    private readonly ITenantInfoService _info = Substitute.For<ITenantInfoService>();

    private LinkedStopMilesService CreateService() => new(_query, _command, _rate, _info);

    private static LinkedStopDto Stop(int id, bool manual = false) => new()
    {
        StopNumber = id, JobId = id, JobNumber = $"J-{id}", DeliveryLatitude = id + 1m, DeliveryLongitude = id + 1m,
        MilesAreManual = manual
    };

    private void Road(decimal fromLat, decimal toLat, double miles) =>
        _rate.GetRoadDistanceUnroundedMilesAsync(fromLat, fromLat, toLat, toLat).Returns(miles);

    private List<LinkedStopDto> OneStopRoute()
    {
        var stops = new List<LinkedStopDto> { Stop(1) };
        _query.GetLinkedStopsAsync(1).Returns(stops);
        _query.GetRouteCoordinatesAsync(1).Returns(Parent);
        Road(1m, 2m, 40.0);
        Road(2m, 9m, 32.4);
        Road(1m, 9m, 60.0);
        return stops;
    }

    [Fact]
    public async Task RecalculateAsync_StoresTheDefaultMilesAndRouteKeyOnTheStop()
    {
        _info.IsUsTenant().Returns(true);
        var stops = OneStopRoute();

        await CreateService().RecalculateAsync(1);

        await _command.Received(1).SetLinkedStopDefaultMilesAsync(1, 12, stops[0].RouteKey!);
        Assert.NotNull(stops[0].RouteKey);
    }

    private static DD_fncJob_StopChargeBasisResult MileageBasis(bool useStopMileage = true) => new()
    {
        HasSet = true, ExtraStop = 37.5m, ExtraStopDP = 18m, UseStopMileage = useStopMileage,
        IsDistanceRate = true, PerDistanceRate = 1.95m, DriverPerDistanceRate = 1m
    };

    [Fact]
    public async Task RecalculateAsync_StopMileageOn_RewritesTheStopsBreakdownWithTheMilesLine()
    {
        _info.IsUsTenant().Returns(true);
        OneStopRoute();
        _query.GetStopChargeBasisAsync(1).Returns(MileageBasis());

        await CreateService().RecalculateAsync(1);

        await _command.Received(1).SetLinkedStopPricingBreakdownAsync(
            1, "Extra Stop=37.50~18.00|Stop Miles (12 mi)=23.40~12.00");
    }

    [Fact]
    public async Task RecalculateAsync_StopMileageOff_LeavesTheBreakdownAlone()
    {
        _info.IsUsTenant().Returns(true);
        OneStopRoute();
        _query.GetStopChargeBasisAsync(1).Returns(MileageBasis(useStopMileage: false));

        await CreateService().RecalculateAsync(1);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopPricingBreakdownAsync(default, default!);
    }

    [Fact]
    public async Task RecalculateAsync_NonUsTenant_StoresKilometres()
    {
        _info.IsUsTenant().Returns(false);
        OneStopRoute();

        await CreateService().RecalculateAsync(1);

        await _command.Received(1).SetLinkedStopDefaultMilesAsync(1, 20, Arg.Any<string>());
    }

    [Fact]
    public async Task RecalculateAsync_ManualStop_IsNotWritten()
    {
        _info.IsUsTenant().Returns(true);
        var stops = new List<LinkedStopDto> { Stop(1, manual: true) };
        _query.GetLinkedStopsAsync(1).Returns(stops);
        _query.GetRouteCoordinatesAsync(1).Returns(Parent);
        Road(1m, 2m, 40.0);
        Road(2m, 9m, 32.4);
        Road(1m, 9m, 60.0);

        await CreateService().RecalculateAsync(1);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopDefaultMilesAsync(default, default, default!);
    }

    [Fact]
    public async Task RecalculateAsync_StopThatCannotBeMeasured_IsNotWritten()
    {
        _info.IsUsTenant().Returns(true);
        _query.GetLinkedStopsAsync(1).Returns(new List<LinkedStopDto> { Stop(1) });
        _query.GetRouteCoordinatesAsync(1).Returns(Parent);

        await CreateService().RecalculateAsync(1);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopDefaultMilesAsync(default, default, default!);
    }

    [Fact]
    public async Task RecalculateAsync_StopMileageOn_StoresTheChargeFuelAndDriverPayOnTheStop()
    {
        _info.IsUsTenant().Returns(true);
        OneStopRoute();
        var basis = MileageBasis();
        basis.ApplyExtraStopFuel = true;
        basis.UseDistanceFuel = true;
        basis.Mfv = 0.25m;
        _query.GetStopChargeBasisAsync(1).Returns(basis);

        await CreateService().RecalculateAsync(1);

        await _command.Received(1).SetLinkedStopChargesAsync(1, 60.9m, 15.23m, 30m, 0m);
    }

    [Fact]
    public async Task RecalculateAsync_StopWithAHandEditedBreakdown_IsLeftAlone()
    {
        _info.IsUsTenant().Returns(true);
        var stops = OneStopRoute();
        stops[0].HasCustomBreakdown = true;
        _query.GetStopChargeBasisAsync(1).Returns(MileageBasis());

        await CreateService().RecalculateAsync(1);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopPricingBreakdownAsync(default, default!);
        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopChargesAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task RecalculateAsync_StopMadeManualWhileRecalculating_IsPricedFromItsManualMiles()
    {
        _info.IsUsTenant().Returns(true);
        var measured = new List<LinkedStopDto> { Stop(1) };
        var reloaded = new List<LinkedStopDto> { Stop(1, manual: true) };
        reloaded[0].MilesAdded = 7m;
        _query.GetLinkedStopsAsync(1).Returns(measured, reloaded);
        _query.GetRouteCoordinatesAsync(1).Returns(Parent);
        Road(1m, 2m, 40.0);
        Road(2m, 9m, 32.4);
        Road(1m, 9m, 60.0);
        _query.GetStopChargeBasisAsync(1).Returns(MileageBasis());

        await CreateService().RecalculateAsync(1);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopPricingBreakdownAsync(default, default!);
    }

    [Fact]
    public async Task RecalculateAsync_ParentNotFound_DoesNothing()
    {
        _query.GetLinkedStopsAsync(1).Returns([Stop(1)]);
        _query.GetRouteCoordinatesAsync(1).Returns((JobRouteCoordinates)null!);

        await CreateService().RecalculateAsync(1);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopDefaultMilesAsync(default, default, default!);
    }

    [Fact]
    public async Task RecalculateAsync_NoBasisRow_LeavesTheBreakdownAlone()
    {
        _info.IsUsTenant().Returns(true);
        OneStopRoute();
        _query.GetStopChargeBasisAsync(1).Returns((DD_fncJob_StopChargeBasisResult?)null);

        await CreateService().RecalculateAsync(1);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopPricingBreakdownAsync(default, default!);
    }

    [Fact]
    public async Task RepriceStopAsync_NonUsTenant_LabelsTheMilesLineInKilometres()
    {
        _info.IsUsTenant().Returns(false);
        var stop = new LinkedStopDto { JobId = 5, MilesAdded = 7.25m, MilesAreManual = true };
        _query.GetLinkedStopsAsync(1).Returns([stop]);
        _query.GetStopChargeBasisAsync(1).Returns(MileageBasis());

        await CreateService().RepriceStopAsync(1, 5);

        await _command.Received(1).SetLinkedStopPricingBreakdownAsync(5, Arg.Is<string>(t => t.Contains("Stop Miles (7.25 km)")));
    }

    [Fact]
    public async Task RecalculateAfterVoidAsync_VoidedStopWithAParent_RecalculatesTheParent()
    {
        _query.GetJobParentIdAsync(5).Returns(1);
        _query.GetLinkedStopsAsync(1).Returns(new List<LinkedStopDto>());

        await CreateService().RecalculateAfterVoidAsync(5);

        await _query.Received(1).GetLinkedStopsAsync(1);
    }

    [Fact]
    public async Task RecalculateAfterVoidAsync_NoParent_DoesNothing()
    {
        _query.GetJobParentIdAsync(5).Returns((int?)null);

        await CreateService().RecalculateAfterVoidAsync(5);

        await _query.DidNotReceiveWithAnyArgs().GetLinkedStopsAsync(default);
    }

    [Fact]
    public async Task RecalculateAfterVoidAsync_RecalculationFails_DoesNotThrow()
    {
        _query.GetJobParentIdAsync(5).Returns(1);
        _query.GetLinkedStopsAsync(1).Returns<IReadOnlyList<LinkedStopDto>>(_ => throw new InvalidOperationException("boom"));

        await CreateService().RecalculateAfterVoidAsync(5);
    }

    [Fact]
    public async Task RecalculateAsync_NoStops_DoesNothing()
    {
        _query.GetLinkedStopsAsync(1).Returns(new List<LinkedStopDto>());

        await CreateService().RecalculateAsync(1);

        await _query.DidNotReceiveWithAnyArgs().GetRouteCoordinatesAsync(default);
    }

    [Fact]
    public async Task RepriceStopAsync_ManualMilesAndDriverPayMiles_RewritesTheStopsBreakdownFromThem()
    {
        _info.IsUsTenant().Returns(true);
        var stop = new LinkedStopDto { JobId = 5, MilesAdded = 7.25m, MilesAreManual = true, DriverPayDistance = 4m };
        _query.GetLinkedStopsAsync(1).Returns([stop]);
        _query.GetStopChargeBasisAsync(1).Returns(MileageBasis());

        await CreateService().RepriceStopAsync(1, 5);

        await _command.Received(1).SetLinkedStopPricingBreakdownAsync(
            5, "Extra Stop=37.50~18.00|Stop Miles (7.25 mi)=14.14~4.00");
    }

    [Fact]
    public async Task RepriceStopAsync_StopMileageOff_LeavesTheBreakdownAlone()
    {
        _query.GetLinkedStopsAsync(1).Returns([new LinkedStopDto { JobId = 5, MilesAdded = 7m }]);
        _query.GetStopChargeBasisAsync(1).Returns(MileageBasis(useStopMileage: false));

        await CreateService().RepriceStopAsync(1, 5);

        await _command.DidNotReceiveWithAnyArgs().SetLinkedStopPricingBreakdownAsync(default, default!);
    }
}
