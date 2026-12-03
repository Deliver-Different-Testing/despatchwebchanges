using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using NSubstitute;

namespace DespatchWeb.Tests.Helpers;

public class LinkedStopDetourMilesTests
{
    private static readonly JobCoordinates Pickup = new(1m, 1m);
    private static readonly JobCoordinates Delivery = new(9m, 9m);
    private static readonly JobRouteCoordinates Parent = new(Pickup, Delivery);

    private readonly IRateJobService _rateJobService = Substitute.For<IRateJobService>();

    private static LinkedStopDto Stop(int n, decimal? lat, decimal? lng) =>
        new() { StopNumber = n, JobId = n, JobNumber = $"J-{n}", DeliveryLatitude = lat, DeliveryLongitude = lng };

    private void Road(decimal fromLat, decimal toLat, double miles) =>
        _rateJobService.GetRoadDistanceUnroundedMilesAsync(fromLat, fromLat, toLat, toLat).Returns(miles);

    [Fact]
    public async Task ApplyAsync_SingleStop_IsTheExtraDistanceItAddsToTheRoute()
    {
        Road(1m, 2m, 40.4);
        Road(2m, 9m, 30.3);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Equal(11, stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_RoundsOnceOnTheTrueDifference_NotOnEachLeg()
    {
        Road(1m, 2m, 20.5);
        Road(2m, 9m, 20.5);
        Road(1m, 9m, 40.4);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Equal(1, stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_WithADistanceFactor_ConvertsTheUnroundedDetourBeforeRoundingOnce()
    {
        Road(1m, 2m, 40.0);
        Road(2m, 9m, 32.4);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops, 1.609344m);

        Assert.Equal(20, stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_KeysEachStopByItsPreviousStopAndNextPoints()
    {
        Road(1m, 2m, 40.0);
        Road(2m, 9m, 32.4);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Equal(LinkedStopRouteKey.Compute(Pickup, new JobCoordinates(2m, 2m), Delivery), stops[0].RouteKey);
    }

    [Fact]
    public async Task ApplyAsync_LegThatMeasuresZeroMiles_IsZeroNotUnknown()
    {
        Road(1m, 2m, 0.0);
        Road(2m, 9m, 60.0);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Equal(0, stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_NoRouteFound_IsUnknown()
    {
        _rateJobService.GetRoadDistanceUnroundedMilesAsync(1m, 1m, 2m, 2m).Returns((double?)null);
        Road(2m, 9m, 30.0);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Null(stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_StopOnTheWay_AddsNothing()
    {
        Road(1m, 2m, 20.0);
        Road(2m, 9m, 40.0);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Equal(0, stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_StopShorterThanTheDirectRoute_IsNeverBelowZero()
    {
        Road(1m, 2m, 10.0);
        Road(2m, 9m, 10.0);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Equal(0, stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_SeveralStops_UsesEachStopsNeighboursInStopOrder()
    {
        Road(1m, 2m, 20.0);
        Road(2m, 3m, 20.0);
        Road(1m, 3m, 30.0);
        Road(3m, 9m, 30.0);
        Road(2m, 9m, 45.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m), Stop(2, 3m, 3m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Equal(10, stops[0].MilesAdded);
        Assert.Equal(5, stops[1].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_StopWithoutCoordinates_IsUnknownAndSkippedAsANeighbour()
    {
        Road(1m, 3m, 20.0);
        Road(3m, 9m, 40.0);
        Road(1m, 9m, 50.0);
        var stops = new List<LinkedStopDto> { Stop(1, null, null), Stop(2, 3m, 3m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Null(stops[0].MilesAdded);
        Assert.Equal(10, stops[1].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_ParentWithoutPickupCoordinates_IsUnknown()
    {
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(
            _rateJobService, new JobRouteCoordinates(new JobCoordinates(null, null), Delivery), stops);

        Assert.Null(stops[0].MilesAdded);
    }

    [Fact]
    public async Task ApplyAsync_StopAtTheParentsDeliveryCoordinates_IsUnknownWithoutLookups()
    {
        var stops = new List<LinkedStopDto> { Stop(1, 9m, 9m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Null(stops[0].MilesAdded);
        await _rateJobService.DidNotReceiveWithAnyArgs().GetRoadDistanceUnroundedMilesAsync(default, default, default, default);
    }

    [Fact]
    public async Task ApplyAsync_RouteLookupFails_LeavesThatStopUnknown()
    {
        _rateJobService.GetRoadDistanceUnroundedMilesAsync(1m, 1m, 2m, 2m).Returns<double?>(_ => throw new ApplicationException("HERE down"));
        Road(2m, 9m, 30.0);
        Road(1m, 9m, 60.0);
        var stops = new List<LinkedStopDto> { Stop(1, 2m, 2m) };

        await LinkedStopDetourMiles.ApplyAsync(_rateJobService, Parent, stops);

        Assert.Null(stops[0].MilesAdded);
    }
}
