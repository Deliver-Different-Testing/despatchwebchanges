using DespatchWeb.Helpers;

namespace DespatchWeb.Tests.Integration;

[Trait("Category", "Integration")]
public class TForceRatingTests
{
    [Fact]
    public async Task T2_100_miles_is_base_195_75_plus_25_percent_fuel()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);

        var rate = await RatingDb.QuoteAsync(tx, client, miles: 100m);

        Assert.Equal(244.69m, Math.Round(rate.Total, 2));
        Assert.Equal(48.94m, Math.Round(rate.Fuel, 2));
        Assert.Contains("Base=30", rate.Notes);
        Assert.Contains("85 mi charged", rate.Notes);
    }

    [Fact]
    public async Task T4_92_miles_is_base_180_15_plus_fuel()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);

        var rate = await RatingDb.QuoteAsync(tx, client, miles: 92m);

        Assert.Equal(180.15m, Math.Round(rate.Total - rate.Fuel, 2));
        Assert.Equal(45.04m, Math.Round(rate.Fuel, 2));
        Assert.Contains("77 mi charged", rate.Notes);
    }

    [Fact]
    public async Task T7_375_miles_after_hours_has_base_732_fuel_183_and_25_after_hours_without_fuel()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);

        var rate = await RatingDb.QuoteAsync(tx, client, miles: 375m, at: RatingDb.NightWednesday);

        Assert.Equal(183.00m, Math.Round(rate.Fuel, 2));
        Assert.Equal(732.00m + 183.00m + 25.00m, Math.Round(rate.Total, 2));
        Assert.Contains("After Hours=25", rate.Notes);
        Assert.DoesNotContain("After Hours Fuel", rate.Notes);
    }

    [Fact]
    public async Task T7_lodging_and_tolls_carry_no_fuel_and_the_job_adds_up_to_1120_85()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);
        var jobId = await RatingDb.AnyJobAsync(tx);

        var rate = await RatingDb.QuoteAsync(tx, client, miles: 375m, at: RatingDb.NightWednesday);
        await RatingDb.RateAccessorialsAsync(tx, jobId, 375m);
        var charges = await RatingDb.AddTollsAsync(tx, jobId, 55.85m);

        var lodging = Assert.Single(charges, c => c.Name == "Lodging");
        var tolls = Assert.Single(charges, c => c.Name == "Tolls");
        Assert.Equal(125.00m, lodging.Amount);
        Assert.Equal(55.85m, tolls.Amount);
        Assert.Equal(1120.85m, Math.Round(rate.Total + lodging.Amount!.Value + tolls.Amount!.Value, 2));
    }

    [Fact]
    public async Task T6b_add_stop_on_extra_charge_set_25_is_37_50_with_18_driver_pay()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);
        await RatingDb.ConfigureExtraStopSetAsync(tx, useStopMileage: false);

        var stop = StopChargeCalculator.Compute(await RatingDb.StopBasisAsync(tx, client));

        Assert.True(stop.FromSet);
        var line = Assert.Single(stop.Lines);
        Assert.Equal(37.50m, line.Charge);
        Assert.Equal(18.00m, line.Cost);
    }

    [Fact]
    public async Task T6_add_stop_with_no_extra_charge_set_is_20_with_10_driver_pay()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);
        await RatingDb.RemoveExtraStopSetAsync(tx);

        var stop = StopChargeCalculator.Compute(await RatingDb.StopBasisAsync(tx, client));

        Assert.False(stop.FromSet);
        var line = Assert.Single(stop.Lines);
        Assert.Equal(20.00m, line.Charge);
        Assert.Equal(10.00m, line.Cost);
    }

    [Fact]
    public async Task T5_linked_stop_with_12_extra_miles_adds_23_40_of_stop_miles()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);
        await RatingDb.ConfigureExtraStopSetAsync(tx, useStopMileage: true);

        var stop = StopChargeCalculator.Compute(await RatingDb.StopBasisAsync(tx, client), billedMiles: 12m);

        Assert.Equal(37.50m, stop.Lines.Single(l => l.Name == StopChargeCalculator.ExtraStopName).Charge);
        Assert.Equal(23.40m, stop.Lines.Single(l => l.Name.StartsWith("Stop Miles (")).Charge);
    }

    [Fact]
    public async Task T5_stop_fuel_follows_the_set_flags()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);
        await RatingDb.ConfigureExtraStopSetAsync(tx, useStopMileage: true, applyStopFuel: true);

        var stop = StopChargeCalculator.Compute(await RatingDb.StopBasisAsync(tx, client), billedMiles: 12m);

        Assert.Equal(9.38m, stop.Lines.Single(l => l.Name == StopChargeCalculator.ExtraStopFuelName).Charge);
        Assert.Equal(5.85m, stop.Lines.Single(l => l.Name == StopChargeCalculator.StopMilesFuelName).Charge);
    }

    [Fact]
    public async Task T5c_with_stop_mileage_switched_off_only_the_stop_charge_applies()
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        var client = await RatingDb.SeedTForceAsync(tx);
        await RatingDb.ConfigureExtraStopSetAsync(tx, useStopMileage: false);

        var stop = StopChargeCalculator.Compute(await RatingDb.StopBasisAsync(tx, client), billedMiles: 12m);

        var line = Assert.Single(stop.Lines);
        Assert.Equal(37.50m, line.Charge);
    }

    [Theory]
    [InlineData(365, false)]
    [InlineData(366, true)]
    public async Task T8_lodging_applies_only_over_365_miles_and_has_its_own_driver_pay(int miles, bool expectLodging)
    {
        RatingDb.SkipUnlessConfigured();
        await using var tx = await RatingDb.BeginAsync();
        await RatingDb.SeedTForceAsync(tx);
        var jobId = await RatingDb.AnyJobAsync(tx);

        var charges = await RatingDb.RateAccessorialsAsync(tx, jobId, miles);

        if (!expectLodging)
        {
            Assert.DoesNotContain(charges, c => c.Name == "Lodging");
            return;
        }

        var lodging = Assert.Single(charges, c => c.Name == "Lodging");
        Assert.Equal(125.00m, lodging.Amount);
        Assert.Equal(50.00m, lodging.DriverAmount);
    }
}
