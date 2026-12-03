using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using Serilog;

namespace DespatchWeb.Helpers;

/// <summary>
/// Fills in each linked stop's miles added: the extra distance the stop adds to the route, that is
/// (previous point to stop to next point) less (previous point to next point), never below zero, rounded to
/// whole miles (or kilometres, through the distance factor). The route runs from the parent's pickup through the stops in order to the parent's delivery.
/// </summary>
public static class LinkedStopDetourMiles
{
    public static async Task ApplyAsync(
        IRateJobService rateJobService, JobRouteCoordinates parent, IReadOnlyList<LinkedStopDto> stops,
        decimal distanceFactor = 1m)
    {
        var points = new List<JobCoordinates>(stops.Count);
        foreach (var stop in stops)
        {
            var point = new JobCoordinates(stop.DeliveryLatitude, stop.DeliveryLongitude);
            // A stop at the parent's delivery is one created before it was geocoded (it copied the parent's).
            points.Add(HasCoordinates(point) && point != parent.Delivery ? point : null);
        }

        var distances = new Dictionary<(JobCoordinates, JobCoordinates), Task<decimal?>>();
        Task<decimal?> Distance(JobCoordinates from, JobCoordinates to)
        {
            if (!distances.TryGetValue((from, to), out var task))
            {
                task = MeasureAsync(rateJobService, from, to);
                distances[(from, to)] = task;
            }

            return task;
        }

        var detours = new Task<int?>[stops.Count];
        for (var i = 0; i < stops.Count; i++)
        {
            detours[i] = points[i] is null
                ? Task.FromResult<int?>(null)
                : DetourAsync(Distance, Previous(points, i, parent), points[i], Next(points, i, parent), distanceFactor);
        }

        var miles = await Task.WhenAll(detours);
        for (var i = 0; i < stops.Count; i++)
        {
            stops[i].MilesAdded = miles[i];
            stops[i].RouteKey = points[i] is null
                ? null
                : LinkedStopRouteKey.Compute(Previous(points, i, parent), points[i], Next(points, i, parent));
        }
    }

    private static JobCoordinates Previous(IReadOnlyList<JobCoordinates> points, int index, JobRouteCoordinates parent)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (points[i] is not null)
            {
                return points[i];
            }
        }

        return parent.Pickup;
    }

    private static JobCoordinates Next(IReadOnlyList<JobCoordinates> points, int index, JobRouteCoordinates parent)
    {
        for (var i = index + 1; i < points.Count; i++)
        {
            if (points[i] is not null)
            {
                return points[i];
            }
        }

        return parent.Delivery;
    }

    private static async Task<int?> DetourAsync(
        Func<JobCoordinates, JobCoordinates, Task<decimal?>> distance,
        JobCoordinates previous, JobCoordinates stop, JobCoordinates next, decimal distanceFactor)
    {
        if (!HasCoordinates(previous) || !HasCoordinates(next))
        {
            return null;
        }

        var toStop = distance(previous, stop);
        var fromStop = distance(stop, next);
        var direct = distance(previous, next);
        await Task.WhenAll(toStop, fromStop, direct);

        if (toStop.Result is null || fromStop.Result is null || direct.Result is null)
        {
            return null;
        }

        var added = Math.Max(0m, toStop.Result.Value + fromStop.Result.Value - direct.Result.Value) * distanceFactor;
        return (int)Math.Round(added, MidpointRounding.AwayFromZero);
    }

    private static async Task<decimal?> MeasureAsync(IRateJobService rateJobService, JobCoordinates from, JobCoordinates to)
    {
        if (from == to)
        {
            return 0m;
        }

        try
        {
            var miles = await rateJobService.GetRoadDistanceUnroundedMilesAsync(
                from.Latitude, from.Longitude, to.Latitude, to.Longitude);
            return miles is null ? null : (decimal)miles.Value;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not measure a distance for a linked stop");
            return null;
        }
    }

    private static bool HasCoordinates(JobCoordinates c) =>
        c is { Latitude: not null and not 0, Longitude: not null and not 0 };
}
