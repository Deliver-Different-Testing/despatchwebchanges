using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using NSubstitute;

namespace DespatchWeb.Tests.Helpers;

public class LinkedStopLegMilesTests
{
    private readonly IRateJobService _rateJobService = Substitute.For<IRateJobService>();

    private static LinkedStopDto Stop(int n, decimal? lat, decimal? lng) =>
        new() { StopNumber = n, JobId = n, JobNumber = $"J-{n}", DeliveryLatitude = lat, DeliveryLongitude = lng };

    [Fact]
    public async Task ApplyAsync_ChainsLegsFromTheParentThroughEachStop()
    {
        _rateJobService.GetRoadDistanceMilesAsync(1m, 1m, 2m, 2m).Returns(44.9);
        _rateJobService.GetRoadDistanceMilesAsync(2m, 2m, 3m, 3m).Returns(35.6);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m), Stop(2, 3m, 3m) };

        await LinkedStopLegMiles.ApplyAsync(_rateJobService, new JobCoordinates(1m, 1m), stops);

        Assert.Equal(45, stops[0].MilesAdded);
        Assert.Equal(36, stops[1].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_StopWithoutCoordinates_IsUnknownAndBreaksTheChain()
    {
        _rateJobService.GetRoadDistanceMilesAsync(Arg.Any<decimal?>(), Arg.Any<decimal?>(), Arg.Any<decimal?>(), Arg.Any<decimal?>()).Returns(10.0);
        var stops = new List<LinkedStopDto> { Stop(1, null, null), Stop(2, 3m, 3m) };

        await LinkedStopLegMiles.ApplyAsync(_rateJobService, new JobCoordinates(1m, 1m), stops);

        Assert.Null(stops[0].MilesAdded);
        Assert.Null(stops[1].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_ParentWithoutCoordinates_LeavesFirstStopUnknownButMeasuresLaterLegs()
    {
        _rateJobService.GetRoadDistanceMilesAsync(2m, 2m, 3m, 3m).Returns(7.2);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m), Stop(2, 3m, 3m) };

        await LinkedStopLegMiles.ApplyAsync(_rateJobService, null, stops);

        Assert.Null(stops[0].MilesAdded);
        Assert.Equal(7, stops[1].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_StopAtTheSameCoordinatesAsThePreviousPoint_IsUnknown()
    {
        var stops = new List<LinkedStopDto> { Stop(1, 1m, 1m) };

        await LinkedStopLegMiles.ApplyAsync(_rateJobService, new JobCoordinates(1m, 1m), stops);

        Assert.Null(stops[0].MilesAdded);
        await _rateJobService.DidNotReceiveWithAnyArgs().GetRoadDistanceMilesAsync(default, default, default, default);
    }

    [Fact]
    public async Task ApplyAsync_RouteLookupFails_LeavesThatLegUnknownAndContinues()
    {
        _rateJobService.GetRoadDistanceMilesAsync(1m, 1m, 2m, 2m).Returns<double>(_ => throw new ApplicationException("HERE down"));
        _rateJobService.GetRoadDistanceMilesAsync(2m, 2m, 3m, 3m).Returns(5.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m), Stop(2, 3m, 3m) };

        await LinkedStopLegMiles.ApplyAsync(_rateJobService, new JobCoordinates(1m, 1m), stops);

        Assert.Null(stops[0].MilesAdded);
        Assert.Equal(5, stops[1].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_RouteReturnsZero_IsUnknown()
    {
        _rateJobService.GetRoadDistanceMilesAsync(1m, 1m, 2m, 2m).Returns(0.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopLegMiles.ApplyAsync(_rateJobService, new JobCoordinates(1m, 1m), stops);

        Assert.Null(stops[0].MilesAdded);
    }
}
