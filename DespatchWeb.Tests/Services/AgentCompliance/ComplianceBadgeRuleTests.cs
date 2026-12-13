using DespatchWeb.Services.AgentCompliance;

namespace DespatchWeb.Tests.Services.AgentCompliance;

// Parity with the Configurator's ComplianceBadgeTests: the picker must read the same as the Agents list.
public class ComplianceBadgeRuleTests
{
    private static AgentRequirementStatus Req(string status, Action<AgentRequirementStatus>? tweak = null)
    {
        var r = new AgentRequirementStatus
            { DocumentTypeName = "TSA", Status = status, Source = "import", AsAtUtc = new DateTime(2026, 12, 10) };
        tweak?.Invoke(r);
        return r;
    }

    [Fact]
    public void NoRequirement_NoBadge() => Assert.Null(ComplianceBadgeRule.From(null));

    [Fact]
    public void MissingWithNoConfirmation_NoBadge() =>
        Assert.Null(ComplianceBadgeRule.From(Req("missing", r => { r.Source = "directory"; r.AsAtUtc = null; })));

    [Theory]
    [InlineData("approved", false, false, false, "approved", "green")]
    [InlineData("approved", true, false, false, "expires soon", "amber")]
    [InlineData("approved", false, true, false, "expired", "red")]
    [InlineData("under_review", false, false, false, "pending", "amber")]
    [InlineData("rejected", false, false, false, "not approved", "red")]
    [InlineData("missing", false, false, true, "out of date", "grey")]
    public void States(string status, bool expiring, bool expired, bool outOfDate, string word, string tone)
    {
        var badge = ComplianceBadgeRule.From(Req(status, r =>
        {
            r.IsExpiring = expiring;
            r.IsExpired = expired;
            r.IsOutOfDate = outOfDate;
        }));

        Assert.NotNull(badge);
        Assert.Equal($"TSA: {word}", badge.Label);
        Assert.Equal(tone, badge.Tone);
    }

    [Fact]
    public void OutOfDate_BeatsEverything() =>
        Assert.Equal("grey", ComplianceBadgeRule.From(Req("approved", r => { r.IsOutOfDate = true; r.IsExpired = true; }))!.Tone);

    [Fact]
    public void Expired_BeatsExpiresSoon() =>
        Assert.Equal("TSA: expired", ComplianceBadgeRule.From(Req("approved", r => { r.IsExpired = true; r.IsExpiring = true; }))!.Label);

    [Fact]
    public void Detail_NamesSourceAndAsAt()
    {
        var badge = ComplianceBadgeRule.From(Req("approved", r => { r.SourceText = "Active"; r.ConfirmedBy = "Ralph"; }))!;

        Assert.Contains("Active", badge.Detail);
        Assert.Contains("10 Dec 2026", badge.Detail);
        Assert.Contains("Ralph", badge.Detail);
    }

    [Fact]
    public void UploadedDocument_StillBadges()
    {
        var badge = ComplianceBadgeRule.From(Req("approved", r => { r.Source = "upload"; r.AsAtUtc = null; }))!;

        Assert.Equal("green", badge.Tone);
    }
}
