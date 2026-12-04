using DespatchWeb.EntityClasses;
using DespatchWeb.Helpers;

namespace DespatchWeb.Tests.Helpers;

public class StopChargeCalculatorTests
{
    private static DD_fncJob_StopChargeBasisResult Set25(Action<DD_fncJob_StopChargeBasisResult>? tweak = null)
    {
        var basis = new DD_fncJob_StopChargeBasisResult
        {
            HasSet = true, ExtraChargeID = 25, ExtraStop = 37.5m, ExtraStopDP = 18m, UseStopMileage = true,
            IsDistanceRate = true, PerDistanceRate = 1.95m, DriverPerDistanceRate = 1m, Mfv = 0.2m,
            CourierFuelPercentage = 0.1m
        };
        tweak?.Invoke(basis);
        return basis;
    }

    [Fact]
    public void Compute_TwelveStopMilesOnSet25_IsBase3750PlusMiles2340()
    {
        var lines = StopChargeCalculator.Compute(Set25(), 12m).Lines;

        Assert.Equal(("Extra Stop", 37.5m), (lines[0].Name, lines[0].Charge));
        Assert.Equal(("Stop Miles (12 mi)", 23.4m), (lines[1].Name, lines[1].Charge));
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void Compute_MilesFuelAndDriverPay_FollowTheFlags()
    {
        var lines = StopChargeCalculator.Compute(
            Set25(b => { b.UseDistanceFuel = true; b.UseCourierDistanceFuel = true; }), 12m).Lines;

        var fuel = Assert.Single(lines, l => l.Name == "Stop Miles Fuel");
        Assert.Equal((4.68m, 1.2m), (fuel.Charge, fuel.Cost));
        Assert.Equal(12m, lines[1].Cost);
    }

    [Fact]
    public void Compute_DriverPayDistance_OverridesBilledMilesForDriverPayOnly()
    {
        var lines = StopChargeCalculator.Compute(Set25(), 12m, 10m).Lines;

        Assert.Equal((23.4m, 10m), (lines[1].Charge, lines[1].Cost));
    }

    [Fact]
    public void Compute_ClientPpd_GrossesUpTheChargeAndFuelButNotDriverPay()
    {
        var lines = StopChargeCalculator.Compute(
            Set25(b => { b.Ppd = 0.1m; b.UseDistanceFuel = true; }), 10m).Lines;

        Assert.Equal((21.67m, 10m), (lines[1].Charge, lines[1].Cost));
        Assert.Equal(4.33m, Assert.Single(lines, l => l.Name == "Stop Miles Fuel").Charge);
    }

    [Fact]
    public void Compute_StopMileageOff_IsTheFlatBaseOnly()
    {
        var lines = StopChargeCalculator.Compute(Set25(b => b.UseStopMileage = false), 12m).Lines;

        Assert.Single(lines);
    }

    [Fact]
    public void Compute_ParentRateIsNotADistanceRate_IsTheFlatBaseOnly()
    {
        var lines = StopChargeCalculator.Compute(Set25(b => b.IsDistanceRate = false), 12m).Lines;

        Assert.Single(lines);
    }

    [Fact]
    public void Compute_NoSet_IgnoresMilesAndUsesTwentyAndTen()
    {
        var charge = StopChargeCalculator.Compute(new DD_fncJob_StopChargeBasisResult { HasSet = false, UseStopMileage = true, IsDistanceRate = true, PerDistanceRate = 1.95m }, 12m);

        var line = Assert.Single(charge.Lines);
        Assert.Equal((20m, 10m), (line.Charge, line.Cost));
    }
}
