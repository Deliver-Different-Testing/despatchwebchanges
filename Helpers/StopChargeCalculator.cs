using DespatchWeb.EntityClasses;

namespace DespatchWeb.Helpers;

public sealed record StopChargeLine(string Name, decimal Charge, decimal Cost);

public sealed record StopCharge(IReadOnlyList<StopChargeLine> Lines, bool FromSet, int? ExtraChargeId)
{
    public decimal Charge => Lines.Sum(l => l.Charge);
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

    public static StopCharge Compute(DD_fncJob_StopChargeBasisResult? basis)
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
        }

        return new StopCharge(lines, fromSet, fromSet ? basis!.ExtraChargeID : null);
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
