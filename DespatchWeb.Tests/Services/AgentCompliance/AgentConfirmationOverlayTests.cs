using DespatchWeb.Services.AgentCompliance;

namespace DespatchWeb.Tests.Services.AgentCompliance;

// Parity with the Configurator's AgentConfirmationOverlayTests.
public class AgentConfirmationOverlayTests
{
    private static readonly DateOnly Today = new(2026, 12, 11);
    private const int Stale = 14;

    private static AgentRequirementStatus Missing() => new()
        { DocumentTypeName = "TSA approval", Status = "missing", Source = "directory" };

    private static AgentConfirmationSnapshot Conf(byte status, DateOnly? expiry = null, int daysOld = 1,
        string source = "Import", string? text = "Active")
        => new(status, text, expiry, Today.AddDays(-daysOld).ToDateTime(new TimeOnly(1, 0)), source, "Ralph");

    [Theory]
    [InlineData(1, "approved")]
    [InlineData(2, "under_review")]
    [InlineData(3, "rejected")]
    public void Confirmation_MapsStatus(byte status, string expected)
    {
        var req = Missing();

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(status), Today, Stale);

        Assert.Equal(expected, req.Status);
        Assert.Equal("import", req.Source);
        Assert.Equal("Active", req.SourceText);
        Assert.Equal("Ralph", req.ConfirmedBy);
        Assert.NotNull(req.AsAtUtc);
        Assert.False(req.IsOutOfDate);
    }

    [Fact]
    public void ManualConfirmation_IsSourcedManual()
    {
        var req = Missing();

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(1, source: "Manual"), Today, Stale);

        Assert.Equal("manual", req.Source);
    }

    [Fact]
    public void VerifiedUnexpiredUpload_BeatsConfirmation()
    {
        var req = new AgentRequirementStatus { Status = "approved", Source = "upload", IsExpired = false };

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(3), Today, Stale);

        Assert.Equal("approved", req.Status);
        Assert.Equal("upload", req.Source);
        Assert.Null(req.AsAtUtc);
    }

    [Theory]
    [InlineData("under_review")]
    [InlineData("rejected")]
    public void UnverifiedUpload_DoesNotBeatConfirmation(string uploadStatus)
    {
        var req = new AgentRequirementStatus { Status = uploadStatus, Source = "upload" };

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(1), Today, Stale);

        Assert.Equal("approved", req.Status);
        Assert.Equal("import", req.Source);
    }

    [Fact]
    public void ExpiredUpload_DoesNotBeatConfirmation()
    {
        var req = new AgentRequirementStatus { Status = "approved", Source = "upload", IsExpired = true };

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(1), Today, Stale);

        Assert.Equal("import", req.Source);
        Assert.False(req.IsExpired);
    }

    [Fact]
    public void Approved_ExpiryFlagsFollowTypeWarningDays()
    {
        var far = Missing();
        AgentConfirmationOverlay.Apply(far, 30, 7, Conf(1, Today.AddDays(100)), Today, Stale);
        Assert.False(far.IsExpiring);
        Assert.False(far.IsExpiringUrgent);
        Assert.False(far.IsExpired);
        Assert.Equal(100, far.DaysUntilExpiry);
        Assert.Equal("2027-03-21", far.ExpiryDate);

        var soon = Missing();
        AgentConfirmationOverlay.Apply(soon, 30, 7, Conf(1, Today.AddDays(20)), Today, Stale);
        Assert.True(soon.IsExpiring);
        Assert.False(soon.IsExpiringUrgent);

        var urgent = Missing();
        AgentConfirmationOverlay.Apply(urgent, 30, 7, Conf(1, Today.AddDays(3)), Today, Stale);
        Assert.True(urgent.IsExpiring);
        Assert.True(urgent.IsExpiringUrgent);

        var todayExpiry = Missing();
        AgentConfirmationOverlay.Apply(todayExpiry, 30, 7, Conf(1, Today), Today, Stale);
        Assert.False(todayExpiry.IsExpired);
        Assert.True(todayExpiry.IsExpiringUrgent);

        var expired = Missing();
        AgentConfirmationOverlay.Apply(expired, 30, 7, Conf(1, Today.AddDays(-1)), Today, Stale);
        Assert.True(expired.IsExpired);
        Assert.False(expired.IsExpiring);
        Assert.Equal("approved", expired.Status);
    }

    [Fact]
    public void NotApproved_NeverCarriesExpiryFlags()
    {
        var req = Missing();

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(3, Today.AddDays(-5)), Today, Stale);

        Assert.False(req.IsExpired);
        Assert.Equal("rejected", req.Status);
    }

    [Theory]
    [InlineData(14, false)]
    [InlineData(15, true)]
    public void Confirmation_GoesOutOfDateAfterLimit(int daysOld, bool outOfDate)
    {
        var req = Missing();

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(1, daysOld: daysOld), Today, Stale);

        Assert.Equal(outOfDate, req.IsOutOfDate);
        Assert.Equal(outOfDate ? "missing" : "approved", req.Status);
        Assert.Equal("import", req.Source);
        Assert.NotNull(req.AsAtUtc);
    }

    [Fact]
    public void OutOfDate_ClearsExpiryFlags()
    {
        var req = Missing();

        AgentConfirmationOverlay.Apply(req, 30, 7, Conf(1, Today.AddDays(-30), daysOld: 40), Today, Stale);

        Assert.True(req.IsOutOfDate);
        Assert.False(req.IsExpired);
        Assert.False(req.IsExpiring);
    }
}
