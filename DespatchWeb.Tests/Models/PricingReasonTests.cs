using DespatchWeb.Models.RequestModels;

namespace DespatchWeb.Tests.Models;

public class PricingReasonTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    [InlineData("ab")]
    public void Validate_Optional_AcceptsBlankAndShortReasons(string? reason) =>
        Assert.Null(PricingReason.Validate(reason, PricingReasonMode.Optional));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  a ")]
    [InlineData("ab")]
    public void Validate_Required_RefusesBlankAndShortReasons(string? reason) =>
        Assert.NotNull(PricingReason.Validate(reason, PricingReasonMode.Required));

    [Fact]
    public void Validate_Required_AcceptsThreeCharacters() =>
        Assert.Null(PricingReason.Validate(" abc ", PricingReasonMode.Required));

    [Theory]
    [InlineData(PricingReasonMode.Optional)]
    [InlineData(PricingReasonMode.Required)]
    public void Validate_RefusesOver200Characters_InEitherMode(PricingReasonMode mode)
    {
        Assert.Null(PricingReason.Validate(new string('x', 200), mode));
        Assert.NotNull(PricingReason.Validate(new string('x', 201), mode));
    }

    [Theory]
    [InlineData("required", PricingReasonMode.Required)]
    [InlineData(" Required ", PricingReasonMode.Required)]
    [InlineData("optional", PricingReasonMode.Optional)]
    [InlineData(null, PricingReasonMode.Optional)]
    [InlineData("", PricingReasonMode.Optional)]
    [InlineData("mandatory", PricingReasonMode.Optional)]
    public void ParseMode_OnlyRequiredMeansRequired(string? value, PricingReasonMode expected) =>
        Assert.Equal(expected, PricingReason.ParseMode(value));
}
