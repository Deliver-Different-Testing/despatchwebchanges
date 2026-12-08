using DespatchWeb.Models.RequestModels;

namespace DespatchWeb.Tests.Models;

public class SetManualMilesModelTests
{
    [Fact]
    public void Validate_ValidRequest_ReturnsNull()
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = 92.5m, Reason = "Customer agreed route" };

        Assert.Null(model.Validate(PricingReasonMode.Required));
    }

    [Fact]
    public void Validate_RevertWithReason_ReturnsNull()
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = null, Reason = "Entered in error" };

        Assert.Null(model.Validate(PricingReasonMode.Required));
    }

    [Fact]
    public void Validate_ZeroMiles_IsAllowed()
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = 0m, Reason = "Same-site move" };

        Assert.Null(model.Validate(PricingReasonMode.Required));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    [InlineData(" a ")]
    public void Validate_ReasonMissingOrTooShort_ReturnsError(string? reason)
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = 10m, Reason = reason };

        Assert.NotNull(model.Validate(PricingReasonMode.Required));
    }

    [Fact]
    public void Validate_ReasonTooLong_ReturnsError()
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = 10m, Reason = new string('x', 201) };

        Assert.NotNull(model.Validate(PricingReasonMode.Required));
    }

    [Fact]
    public void Validate_ReasonAtMaxLength_ReturnsNull()
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = 10m, Reason = new string('x', 200) };

        Assert.Null(model.Validate(PricingReasonMode.Required));
    }

    [Fact]
    public void Validate_OptionalMode_AcceptsBlankReason()
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = 10m, Reason = null };

        Assert.Null(model.Validate(PricingReasonMode.Optional));
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(10000.01)]
    public void Validate_MilesOutOfRange_ReturnsError(double miles)
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = (decimal)miles, Reason = "Valid reason" };

        Assert.NotNull(model.Validate(PricingReasonMode.Required));
    }

    [Fact]
    public void Validate_NoJob_ReturnsError()
    {
        var model = new SetManualMilesModel { JobId = 0, Miles = 10m, Reason = "Valid reason" };

        Assert.NotNull(model.Validate(PricingReasonMode.Required));
    }

    [Theory]
    [InlineData("miles", "Miles must be between 0 and 10000")]
    [InlineData("km", "Km must be between 0 and 10000")]
    public void Validate_MilesOutOfRange_NamesTheUnit(string unit, string expected)
    {
        var model = new SetManualMilesModel { JobId = 1, Miles = 10001m, Reason = "Valid reason" };

        Assert.Equal(expected, model.Validate(PricingReasonMode.Required, unit));
    }
}
