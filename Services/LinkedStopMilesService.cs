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

        var isUsTenant = infoService.IsUsTenant();
        var parent = await queryRepository.GetRouteCoordinatesAsync(parentJobId);
        await LinkedStopDetourMiles.ApplyAsync(rateJobService, parent, stops, isUsTenant ? 1m : KilometresPerMile);

        var defaults = stops.Where(s => !s.MilesAreManual && s.MilesAdded.HasValue && s.RouteKey is not null).ToList();
        foreach (var stop in defaults)
        {
            await commandRepository.SetLinkedStopDefaultMilesAsync(stop.JobId, stop.MilesAdded!.Value, stop.RouteKey!);
        }

        var basis = await queryRepository.GetStopChargeBasisAsync(parentJobId);
        if (!StopChargeCalculator.ChargesStopMiles(basis))
        {
            return;
        }

        foreach (var stop in defaults)
        {
            var charge = StopChargeCalculator.Compute(
                basis, stop.MilesAdded, stop.DriverPayDistance, isUsTenant ? "mi" : "km");
            await commandRepository.SetLinkedStopPricingBreakdownAsync(
                stop.JobId, StopChargeCalculator.ToBreakdownText(charge));
        }
    }
}
