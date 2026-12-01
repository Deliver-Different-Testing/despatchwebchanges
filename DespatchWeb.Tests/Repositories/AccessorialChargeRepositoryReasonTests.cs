using DespatchWeb.EntityClasses;
using DespatchWeb.Models.Accessorial;
using DespatchWeb.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Tests.Repositories;

public class AccessorialChargeRepositoryReasonTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private async Task SeedAsync(bool archived)
    {
        await using var seed = _db.CreateContext();
        if (archived)
        {
            seed.TucJobArchives.Add(new TucJobArchive { UcjbId = 100, UcjbNumber = "J100" });
        }
        else
        {
            seed.TucJobs.Add(new TucJob { UcjbId = 100, UcjbNumber = "J100" });
        }

        seed.AccessorialCharges.Add(new AccessorialCharge
            { AccessorialChargeId = 1, Name = "Fuel", ChargeType = "Flat", Active = true });
        seed.JobAccessorialCharges.Add(new JobAccessorialCharge
            { JobAccessorialChargeId = 1, JobId = 100, AccessorialChargeId = 1, AddedAtStage = "Booking" });
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private AccessorialChargeRepository CreateRepository(DespatchContext context) =>
        new(SqliteTestDatabase.CreateFactoryMock(context));

    private static AccessorialReasonEntry Entry() =>
        new(100, "Fuel: 10.00", "Fuel: 5.00", "  Customer agreed price ", 5);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateChargeAsync_WithReasonEntry_WritesJourneyRowOnTheRightTable(bool archived)
    {
        await SeedAsync(archived);
        await using var context = _db.CreateContext();

        await CreateRepository(context).UpdateChargeAsync(1, 10m, 5m, null, null, null, 1, null, "np", Entry());

        await using var check = _db.CreateContext();
        var charge = await check.JobAccessorialCharges.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(5m, charge.OverrideAmount);

        var rows = archived
            ? (await check.JobDeliveryJourneyArchives.Where(j => j.JobId == 100).ToListAsync(TestContext.Current.CancellationToken))
                .Select(j => (j.FieldName, j.OldValue, j.NewValue, j.Comments, j.StaffId)).ToList()
            : (await check.JobDeliveryJourneys.Where(j => j.JobId == 100).ToListAsync(TestContext.Current.CancellationToken))
                .Select(j => (j.FieldName, j.OldValue, j.NewValue, j.Comments, j.StaffId)).ToList();
        var row = Assert.Single(rows);
        Assert.Equal(("PricingChangeReason", "Fuel: 10.00", "Fuel: 5.00", "Customer agreed price", (int?)5), row);
        Assert.Equal(0, archived
            ? await check.JobDeliveryJourneys.CountAsync(TestContext.Current.CancellationToken)
            : await check.JobDeliveryJourneyArchives.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DeleteChargeAsync_WithReasonEntry_DeletesAndRecordsReason()
    {
        await SeedAsync(archived: false);
        await using var context = _db.CreateContext();

        await CreateRepository(context).DeleteChargeAsync(1, new AccessorialReasonEntry(100, "Fuel: 10.00", "Removed", "Charged in error", 5));

        await using var check = _db.CreateContext();
        Assert.Empty(await check.JobAccessorialCharges.ToListAsync(TestContext.Current.CancellationToken));
        var row = await check.JobDeliveryJourneys.SingleAsync(j => j.JobId == 100, TestContext.Current.CancellationToken);
        Assert.Equal("Removed", row.NewValue);
        Assert.Equal("Charged in error", row.Comments);
    }

    [Fact]
    public async Task DeleteChargeAsync_RuleAppliedCharge_WritesSuppressionOnce()
    {
        await SeedAsync(archived: false);
        await using (var seed = _db.CreateContext())
        {
            await seed.JobAccessorialCharges.Where(c => c.JobAccessorialChargeId == 1)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.AppliedByRule, true), TestContext.Current.CancellationToken);
        }

        await using var context = _db.CreateContext();
        await CreateRepository(context).DeleteChargeAsync(1,
            new AccessorialReasonEntry(100, "Fuel: 10.00", "Removed", "Not needed here", 5), "np");

        await using var check = _db.CreateContext();
        var suppression = await check.JobAccessorialChargeSuppressions.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal((100, 1, "np", "Not needed here"),
            (suppression.JobId, suppression.AccessorialChargeId, suppression.SuppressedBy, suppression.Reason));
    }

    [Fact]
    public async Task DeleteChargeAsync_ManualCharge_WritesNoSuppression()
    {
        await SeedAsync(archived: false);
        await using var context = _db.CreateContext();

        await CreateRepository(context).DeleteChargeAsync(1,
            new AccessorialReasonEntry(100, "Fuel: 10.00", "Removed", "Charged in error", 5), "np");

        await using var check = _db.CreateContext();
        Assert.Empty(await check.JobAccessorialChargeSuppressions.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApplyDistanceRulesAsync_ManuallyRatedJob_ChangesNothing()
    {
        await using (var seed = _db.CreateContext())
        {
            seed.TucJobs.Add(new TucJob { UcjbId = 100, UcjbNumber = "J100", RatedManually = true });
            seed.JobAccessorialChargeSuppressions.Add(new JobAccessorialChargeSuppression
                { JobId = 100, AccessorialChargeId = 1, SuppressedByUtc = DateTime.UtcNow });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var context = _db.CreateContext();
        await CreateRepository(context).ApplyDistanceRulesAsync(100, "np", clearSuppressions: true);

        await using var check = _db.CreateContext();
        Assert.Single(await check.JobAccessorialChargeSuppressions.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApplyDistanceRulesAsync_ArchivedJob_ChangesNothing()
    {
        await using (var seed = _db.CreateContext())
        {
            seed.TucJobArchives.Add(new TucJobArchive { UcjbId = 100, UcjbNumber = "J100" });
            seed.JobAccessorialChargeSuppressions.Add(new JobAccessorialChargeSuppression
                { JobId = 100, AccessorialChargeId = 1, SuppressedByUtc = DateTime.UtcNow });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var context = _db.CreateContext();
        await CreateRepository(context).ApplyDistanceRulesAsync(100, "np", clearSuppressions: true);

        await using var check = _db.CreateContext();
        Assert.Single(await check.JobAccessorialChargeSuppressions.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task UpdateChargeAsync_WithoutReasonEntry_WritesNoJourneyRow()
    {
        await SeedAsync(archived: false);
        await using var context = _db.CreateContext();

        await CreateRepository(context).UpdateChargeAsync(1, 10m, null, null, null, null, 2, "note", "np");

        await using var check = _db.CreateContext();
        Assert.Empty(await check.JobDeliveryJourneys.ToListAsync(TestContext.Current.CancellationToken));
    }
}