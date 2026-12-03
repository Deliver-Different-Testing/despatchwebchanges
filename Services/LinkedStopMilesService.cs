using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;

namespace DespatchWeb.Services;

public sealed class LinkedStopMilesService(
    IJobQueryRepository queryRepository,
    IJobCommandRepository commandRepository,
    IRateJobService rateJobService,
    ITenantInfoService infoService) : ILinkedStopMilesService
{
    private const decimal KilometresPerMile = 1.609344m;

    public async Task RecalculateAsync(int parentJobId)
    {
        var stops = await queryRepository.GetLinkedStopsAsync(parentJobId);
        if (stops.Count == 0)
        {
            return;
        }

        var parent = await queryRepository.GetRouteCoordinatesAsync(parentJobId);
        var distanceFactor = infoService.IsUsTenant() ? 1m : KilometresPerMile;
        await LinkedStopDetourMiles.ApplyAsync(rateJobService, parent, stops, distanceFactor);

        foreach (var stop in stops.Where(s => !s.MilesAreManual && s.MilesAdded.HasValue && s.RouteKey is not null))
        {
            await commandRepository.SetLinkedStopDefaultMilesAsync(stop.JobId, stop.MilesAdded!.Value, stop.RouteKey!);
        }
    }
}
