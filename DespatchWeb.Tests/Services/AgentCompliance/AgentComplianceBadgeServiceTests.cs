using DespatchWeb.EntityClasses;
using DespatchWeb.Services.AgentCompliance;

namespace DespatchWeb.Tests.Services.AgentCompliance;

public class AgentComplianceBadgeServiceTests : IAsyncDisposable
{
    private const int TypeId = 7;
    private static readonly DateTime Now = new(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc);

    private readonly SqliteTestDatabase _db = new();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private sealed class FixedTime(DateTime utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utc, TimeSpan.Zero);
    }

    private AgentComplianceBadgeService Service() => new(_db.CreateFactoryMock(), new FixedTime(Now));

    private async Task SeedAsync(Action<DespatchContext> seed, string? badgeType = "7", string? staleDays = null)
    {
        await using var context = _db.CreateContext();
        if (badgeType is not null)
        {
            context.TenantSettings.Add(new TenantSetting { SettingKey = "Agents.BadgeDocumentTypeId", SettingValue = badgeType });
        }

        if (staleDays is not null)
        {
            context.TenantSettings.Add(new TenantSetting { SettingKey = "Agents.ConfirmationStaleDays", SettingValue = staleDays });
        }

        context.DocumentTypes.Add(NewType());
        seed(context);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static DocumentType NewType(bool active = true) => new()
    {
        Id = TypeId, Name = "TSA", Category = "Other", AppliesTo = "NP", Purpose = "Compliance", IsActive = active,
        ExpiryWarningDays = 30, ExpiryUrgentDays = 7
    };

    private static TucAgentRequirementConfirmation Confirmation(int agentId, byte status, int daysOld = 1,
        bool active = true, DateTime? expiry = null, int? byContactId = null) => new()
    {
        AgentId = agentId, DocumentTypeId = TypeId, Status = status, StatusText = "Active", Source = "Import",
        AsAtUtc = Now.AddDays(-daysOld), ExpiryDate = expiry, IsActive = active, ByContactId = byContactId,
        CreatedUtc = Now
    };

    private static TucAgentDocument Upload(int agentId, string verifyStatus, DateTime uploaded, bool active = true,
        DateTime? expiry = null) => new()
    {
        AgentId = agentId, DocumentTypeId = TypeId, S3key = "k", FileName = "f.pdf", ContentType = "application/pdf",
        UploadedBy = "t", VerifyStatus = verifyStatus, UploadedDate = uploaded, IsActive = active, ExpiryDate = expiry
    };

    [Fact]
    public async Task NoBadgeDocumentTypeChosen_ReturnsNothing()
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1)), badgeType: null);

        Assert.Empty(await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BlankOrInvalidSetting_ReturnsNothing()
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1)), badgeType: "abc");

        Assert.Empty(await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InactiveDocumentType_ReturnsNothing()
    {
        await using (var context = _db.CreateContext())
        {
            context.TenantSettings.Add(new TenantSetting { SettingKey = "Agents.BadgeDocumentTypeId", SettingValue = "7" });
            context.DocumentTypes.Add(NewType(active: false));
            context.TucAgentRequirementConfirmations.Add(Confirmation(1, 1));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Empty(await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task OneQuerySet_BadgesEachAgentFromItsOwnData()
    {
        await SeedAsync(c =>
        {
            c.TucAgentRequirementConfirmations.AddRange(Confirmation(1, 1), Confirmation(2, 3), Confirmation(3, 2));
            c.TucAgentDocuments.Add(Upload(4, "Verified", Now.AddDays(-3)));
        });

        var badges = await Service().GetBadgesAsync([1, 2, 3, 4, 5], TestContext.Current.CancellationToken);

        Assert.Equal("TSA: approved", badges[1].Label);
        Assert.Equal("TSA: not approved", badges[2].Label);
        Assert.Equal("TSA: pending", badges[3].Label);
        Assert.Equal("green", badges[4].Tone);
        Assert.False(badges.ContainsKey(5));
    }

    [Fact]
    public async Task OnlyRequestedAgents_AreBadged()
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.AddRange(Confirmation(1, 1), Confirmation(2, 1)));

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal([1], badges.Keys);
    }

    [Theory]
    [InlineData(14, "approved")]
    [InlineData(15, "out_of_date")]
    public async Task ConfirmationStaleness_DefaultsToFourteenDays(int daysOld, string key)
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1, daysOld)));

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal(key, badges[1].Key);
    }

    [Fact]
    public async Task StaleDaysSetting_IsHonoured()
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1, daysOld: 20)), staleDays: "30");

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal("approved", badges[1].Key);
    }

    [Fact]
    public async Task InactiveConfirmation_IsIgnored()
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1, active: false)));

        Assert.Empty(await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task VerifiedUnexpiredUpload_BeatsConfirmation()
    {
        await SeedAsync(c =>
        {
            c.TucAgentDocuments.Add(Upload(1, "Verified", Now.AddDays(-2), expiry: Now.AddDays(200)));
            c.TucAgentRequirementConfirmations.Add(Confirmation(1, 3));
        });

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal("approved", badges[1].Key);
    }

    [Fact]
    public async Task ExpiredUpload_FallsBackToConfirmation()
    {
        await SeedAsync(c =>
        {
            c.TucAgentDocuments.Add(Upload(1, "Verified", Now.AddDays(-2), expiry: Now.AddDays(-5)));
            c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1));
        });

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal("approved", badges[1].Key);
    }

    [Fact]
    public async Task ExpiredUploadWithNoConfirmation_ReadsExpired()
    {
        await SeedAsync(c => c.TucAgentDocuments.Add(Upload(1, "Verified", Now.AddDays(-2), expiry: Now.AddDays(-5))));

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal("expired", badges[1].Key);
    }

    [Fact]
    public async Task LatestUpload_SupersedesAnEarlierRejection()
    {
        await SeedAsync(c =>
        {
            c.TucAgentDocuments.Add(Upload(1, "Rejected", Now.AddDays(-10)));
            c.TucAgentDocuments.Add(Upload(1, "Verified", Now.AddDays(-1)));
            c.TucAgentDocuments.Add(Upload(1, "Rejected", Now.AddDays(-30), active: false));
        });

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal("approved", badges[1].Key);
    }

    [Fact]
    public async Task ConfirmationExpiringWithinWarningDays_ReadsExpiresSoon()
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1, expiry: Now.Date.AddDays(10))));

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Equal("expires_soon", badges[1].Key);
        Assert.Contains("expires 2026-12-21", badges[1].Detail);
    }

    [Fact]
    public async Task EnteredBy_IsTheContactsName()
    {
        await SeedAsync(c => c.TucAgentRequirementConfirmations.Add(Confirmation(1, 1, byContactId: 55)));
        await using (var context = _db.CreateContext())
        {
            context.TucClientContacts.Add(new TucClientContact
            {
                UcctId = 55, UcctClientId = 10, UcctFirstname = "Ralph", UcctSurname = "Jones", Active = true,
                Created = Now, CreatedBy = "t", LastModified = Now, LastModifiedBy = "t"
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var badges = await Service().GetBadgesAsync([1], TestContext.Current.CancellationToken);

        Assert.Contains("entered by Ralph Jones", badges[1].Detail);
    }
}
