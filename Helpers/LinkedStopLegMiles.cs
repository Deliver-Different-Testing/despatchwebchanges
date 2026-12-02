using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using Serilog;

namespace DespatchWeb.Helpers;

/// <summary>
/// Fills in each linked stop's miles added: the road miles from the previous point (the parent's delivery,
/// then each earlier stop) to this stop, rounded to the nearest whole mile.
/// </summary>
public static class LinkedStopLegMiles
{
    public static async Task ApplyAsync(
        IRateJobService rateJobService, JobCoordinates parent, IReadOnlyList<LinkedStopDto> stops)
    {
        var previous = parent;
        var legs = new List<Task<int?>>(stops.Count);

        foreach (var stop in stops)
        {
            var current = new JobCoordinates(stop.DeliveryLatitude, stop.DeliveryLongitude);
            legs.Add(MeasureLegAsync(rateJobService, previous, current));
            previous = HasCoordinates(current) ? current : null;
        }

        var miles = await Task.WhenAll(legs);
        for (var i = 0; i < stops.Count; i++)
        {
            stops[i].MilesAdded = miles[i];
        }
    }

    private static async Task<int?> MeasureLegAsync(IRateJobService rateJobService, JobCoordinates from, JobCoordinates to)
    {
        // A stop at its predecessor's exact coordinates is a stop created before it was geocoded (it copied the parent's).
        if (!HasCoordinates(from) || !HasCoordinates(to) || from == to)
        {
            return null;
        }

        try
        {
            var miles = await rateJobService.GetRoadDistanceMilesAsync(
                from.Latitude, from.Longitude, to.Latitude, to.Longitude);
            return miles > 0 ? (int)Math.Round(miles, MidpointRounding.AwayFromZero) : null;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not measure the leg miles for a linked stop");
            return null;
        }
    }

    private static bool HasCoordinates(JobCoordinates c) =>
        c is { Latitude: not null and not 0, Longitude: not null and not 0 };
}
