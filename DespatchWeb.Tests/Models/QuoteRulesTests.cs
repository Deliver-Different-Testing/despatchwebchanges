using DespatchWeb.Models.Quotes;

namespace DespatchWeb.Tests.Models;

public class QuoteRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void StateOf_OpenBeforeExpiry() =>
        Assert.Equal(QuoteRules.Open, QuoteRules.StateOf(null, null, null, Now.AddHours(1), Now));

    [Fact]
    public void StateOf_OpenPastExpiryReadsExpiredBeforeTheSweepRuns() =>
        Assert.Equal(QuoteRules.Expired, QuoteRules.StateOf(null, null, null, Now.AddMinutes(-1), Now));

    [Fact]
    public void StateOf_VoidedForExpiryIsExpired() =>
        Assert.Equal(QuoteRules.Expired, QuoteRules.StateOf(null, Now, "Expired", Now.AddDays(-1), Now));

    [Theory]
    [InlineData("Declined")]
    [InlineData("Staff")]
    public void StateOf_VoidedByAPersonIsVoided(string reason) =>
        Assert.Equal(QuoteRules.Voided, QuoteRules.StateOf(null, Now, reason, Now.AddDays(1), Now));

    [Fact]
    public void StateOf_AcceptedWinsOverEverything() =>
        Assert.Equal(QuoteRules.Accepted, QuoteRules.StateOf(Now, Now, "Staff", Now.AddDays(-5), Now));

    [Theory]
    [InlineData(QuoteRules.Expired, true)]
    [InlineData(QuoteRules.Voided, true)]
    [InlineData(QuoteRules.Open, false)]
    [InlineData(QuoteRules.Accepted, false)]
    public void IsClosed_IsExpiredOrVoided(string state, bool expected) => Assert.Equal(expected, QuoteRules.IsClosed(state));

    [Theory]
    [InlineData(50200, false)]
    [InlineData(50201, true)]
    [InlineData(50299, true)]
    [InlineData(50300, false)]
    [InlineData(547, false)]
    public void IsQuoteErrorNumber_OnlyTheQuoteProcedureCodes(int number, bool expected) =>
        Assert.Equal(expected, QuoteRules.IsQuoteErrorNumber(number));

    [Fact]
    public void Utc_MarksAnUnspecifiedSqlValueAsUtc()
    {
        Assert.Equal(DateTimeKind.Utc, QuoteRules.Utc(new DateTime(2026, 12, 21, 3, 0, 0, DateTimeKind.Unspecified)).Kind);
        Assert.Null(QuoteRules.Utc((DateTime?)null));
    }

    [Theory]
    [InlineData("Third man", 200, null)]
    [InlineData("Discount", -20, null)]
    [InlineData("", 200, "A custom charge needs a description.")]
    [InlineData("   ", 200, "A custom charge needs a description.")]
    [InlineData("Third man", 0, "A custom charge needs an amount.")]
    [InlineData("Fuel call-out", 5, "The description can't contain the word Fuel (it would be counted as fuel).")]
    public void ValidateCustomCharge_NeedsADescriptionAndANonZeroAmount(string description, decimal amount, string? expected) =>
        Assert.Equal(expected, QuoteRules.ValidateCustomCharge(description, amount));

    [Fact]
    public void ValidateCustomCharge_RefusesADescriptionLongerThanTheLineHolds() =>
        Assert.NotNull(QuoteRules.ValidateCustomCharge(new string('x', QuoteRules.MaxCustomChargeDescription + 1), 5));

    [Fact]
    public void CustomChargeAccessKey_IsTheBookingRoleAction() => Assert.Equal("booking-custom-charge", QuoteRules.CustomChargeAccessKey);

    [Theory]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(null, false)]
    public void IsStaffClientType_IsTenantOrDfAdminOnly(int? clientTypeId, bool expected) =>
        Assert.Equal(expected, QuoteRules.IsStaffClientType(clientTypeId));
}
