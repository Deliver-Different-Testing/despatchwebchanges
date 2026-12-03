using System.Globalization;
using DespatchWeb.EntityClasses;

namespace DespatchWeb.Helpers;

public sealed record StopChargeLine(string Name, decimal Charge, decimal Cost);

public sealed record StopCharge(IReadOnlyList<StopChargeLine> Lines, bool FromSet, int? ExtraChargeId)
{
    public decimal Charge => Lines.Sum(l => l.Charge);
    public decimal FuelCharge => Lines.Where(IsFuel).Sum(l => l.Charge);
    public decimal ChargeExcludingFuel => Lines.Where(l => !IsFuel(l)).Sum(l => l.Charge);
    public decimal CourierPayment => Lines.Where(l => !IsFuel(l)).Sum(l => l.Cost);
    public decimal CourierFuel => Lines.Where(IsFuel).Sum(l => l.Cost);

    private static bool IsFuel(StopChargeLine line) => line.Name.Contains("Fuel", StringComparison.Ordinal);
}

public static class StopChargeCalculator
{
    public const decimal FallbackCharge = 20m;
    public const decimal FallbackCourierPayment = 10m;
    public const string ExtraStopName = "Extra Stop";
    public const string ExtraStopFuelName = "Extra Stop Fuel";
    public const string StopMilesFuelName = "Stop Miles Fuel";

    public static StopCharge Compute(
        DD_fncJob_StopChargeBasisResult? basis, decimal? billedMiles = null, decimal? driverPayDistance = null,
        string distanceUnit = "mi")
    {
        var fromSet = basis?.HasSet == true;
        var charge = fromSet ? basis!.ExtraStop ?? 0m : FallbackCharge;
        var courier = fromSet ? basis!.ExtraStopDP ?? 0m : FallbackCourierPayment;

        var lines = new List<StopChargeLine> { new(ExtraStopName, charge, courier) };

        if (fromSet)
        {
            var fuel = basis!.ApplyExtraStopFuel == true ? Round(charge * (basis.Mfv ?? 0m)) : 0m;
            var courierFuel = basis.ApplyExtraStopCourierFuel == true
                ? Round(courier * (basis.CourierFuelPercentage ?? 0m))
                : 0m;
            if (fuel != 0m || courierFuel != 0m)
            {
                lines.Add(new StopChargeLine(ExtraStopFuelName, fuel, courierFuel));
            }

            AddStopMilesLines(lines, basis, billedMiles ?? 0m, driverPayDistance, distanceUnit);
        }

        return new StopCharge(lines, fromSet, fromSet ? basis!.ExtraChargeID : null);
    }

    public static bool IsGeneratedLineName(string? name) =>
        name is ExtraStopName or ExtraStopFuelName or StopMilesFuelName
        || name?.StartsWith("Stop Miles (", StringComparison.Ordinal) == true;

    public static bool ChargesStopMiles(DD_fncJob_StopChargeBasisResult? basis) =>
        basis is { HasSet: true, UseStopMileage: true, IsDistanceRate: true };

    public static string ToBreakdownText(StopCharge stopCharge) =>
        string.Join('|', stopCharge.Lines.Select(l => string.Create(CultureInfo.InvariantCulture,
            $"{l.Name}={l.Charge:0.00}~{l.Cost:0.00}")));

    private static void AddStopMilesLines(
        List<StopChargeLine> lines, DD_fncJob_StopChargeBasisResult basis, decimal billedMiles,
        decimal? driverPayDistance, string distanceUnit)
    {
        if (!ChargesStopMiles(basis) || billedMiles <= 0m)
        {
            return;
        }

        var ppd = basis.Ppd ?? 0m;
        var charge = Round(billedMiles * (basis.PerDistanceRate ?? 0m));
        var fuel = basis.UseDistanceFuel == true ? Round(charge * (basis.Mfv ?? 0m)) : 0m;
        if (ppd > 0m)
        {
            charge = Round(charge / (1m - ppd));
            fuel = Round(fuel / (1m - ppd));
        }

        var pay = Round((driverPayDistance ?? billedMiles) * (basis.DriverPerDistanceRate ?? 0m));
        var courierFuel = basis.UseCourierDistanceFuel == true
            ? Round(pay * (basis.CourierFuelPercentage ?? 0m))
            : 0m;

        lines.Add(new StopChargeLine(
            string.Create(CultureInfo.InvariantCulture, $"Stop Miles ({billedMiles:0.##} {distanceUnit})"),
            charge, pay));
        if (fuel != 0m || courierFuel != 0m)
        {
            lines.Add(new StopChargeLine(StopMilesFuelName, fuel, courierFuel));
        }
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
