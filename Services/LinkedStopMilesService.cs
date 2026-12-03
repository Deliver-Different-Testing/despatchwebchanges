using DespatchWeb.EntityClasses;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;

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
            await WriteBreakdownAsync(basis, stop, isUsTenant);
        }
    }

    public async Task RepriceStopAsync(int parentJobId, int stopJobId)
    {
        var stop = (await queryRepository.GetLinkedStopsAsync(parentJobId)).FirstOrDefault(s => s.JobId == stopJobId);
        if (stop is null)
        {
            return;
        }

        var basis = await queryRepository.GetStopChargeBasisAsync(parentJobId);
        if (StopChargeCalculator.ChargesStopMiles(basis))
        {
            await WriteBreakdownAsync(basis, stop, infoService.IsUsTenant());
        }
    }

    private async Task WriteBreakdownAsync(DD_fncJob_StopChargeBasisResult? basis, LinkedStopDto stop, bool isUsTenant)
    {
        var charge = StopChargeCalculator.Compute(
            basis, stop.MilesAdded, stop.DriverPayDistance, isUsTenant ? "mi" : "km");
        await commandRepository.SetLinkedStopPricingBreakdownAsync(
            stop.JobId, StopChargeCalculator.ToBreakdownText(charge));
    }
}
