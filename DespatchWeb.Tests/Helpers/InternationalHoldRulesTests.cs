using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Exceptions;
using DespatchWeb.Helpers;
using DespatchWeb.Services;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Tests.Helpers;

public class InternationalHoldRulesTests : IAsyncDisposable
{
    private const int InternationalSpeed = 1;
    private const int DomesticSpeed = 2;
    private readonly SqliteTestDatabase _db = new();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    [Theory]
    [InlineData(100, InternationalSpeed, null, true)]
    [InlineData(100, InternationalSpeed, 0, true)]
    [InlineData(100, InternationalSpeed, 25, false)]
    [InlineData(100, DomesticSpeed, 0, false)]
    [InlineData(0, InternationalSpeed, 0, false)]
    public async Task EnsureReleasableAsync_RefusesOnlyUnpricedHeldInternationalJobs(int status, int speed,
        int? amount, bool refused)
    {
        await SeedAsync(status, speed, amount);
        await using var context = _db.CreateContext();

        var exception = await Record.ExceptionAsync(() =>
            InternationalHoldRules.EnsureReleasableAsync(context, [1], TestContext.Current.CancellationToken));

        Assert.Equal(refused, exception is InternationalPriceRequiredException);
    }

    [Theory]
    [InlineData(true, null, true, InternationalHoldRules.OnHoldStatusId)]
    [InlineData(true, 25, true, (int)JobStatus.New)]
    [InlineData(true, 0, false, (int)JobStatus.New)]
    [InlineData(false, 0, true, (int)JobStatus.New)]
    public void RestoreStatus_PutsOnlyAVoidedUnpricedInternationalJobBackOnHold(bool wasVoid, int? amount,
        bool international, int expected) =>
        Assert.Equal(expected, InternationalHoldRules.RestoreStatus(wasVoid, amount, international));

    [Theory]
    [InlineData((int)JobStatus.New)]
    [InlineData((int)JobStatus.Dispatched)]
    [InlineData((int)JobStatus.Completed)]
    public async Task SaveChanges_TakingAnUnpricedJobOffHold_IsRefused(int newStatus)
    {
        await SeedAsync(100, InternationalSpeed, null);

        var exception = await Assert.ThrowsAsync<InternationalPriceRequiredException>(
            () => ChangeAsync(j => j.UcjbStatus = newStatus));

        Assert.Equal("Add a price to this international booking before releasing it.", exception.Message);
    }

    [Fact]
    public async Task SaveChanges_PricingAndReleasingTogether_IsAllowed()
    {
        await SeedAsync(100, InternationalSpeed, null);

        await ChangeAsync(j =>
        {
            j.UcjbAmount = 40;
            j.UcjbStatus = (int)JobStatus.New;
        });
    }

    [Fact]
    public async Task SaveChanges_VoidingAnUnpricedHeldJob_IsAllowed()
    {
        await SeedAsync(100, InternationalSpeed, null);

        await ChangeAsync(j =>
        {
            j.UcjbStatus = (int)JobStatus.Void;
            j.UcjbVoid = true;
        });
    }

    [Fact]
    public async Task SaveChanges_ReleasingADomesticUnpricedJob_IsAllowed()
    {
        await SeedAsync(100, DomesticSpeed, null);

        await ChangeAsync(j => j.UcjbStatus = (int)JobStatus.New);
    }

    [Fact]
    public async Task JobCustomsService_ReturnsLinesInOrder_AndNullWithoutCustoms()
    {
        await using (var context = _db.CreateContext())
        {
            context.JobCustoms.Add(new JobCustom { JobId = 1, DutiesPaymentType = "RECIPIENT", TermsOfSale = "DAP" });
            context.JobCustomsCommodities.AddRange(Line(2), Line(1));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var service = new JobCustomsService(_db.CreateFactoryMock());

        var customs = await service.GetAsync(1, TestContext.Current.CancellationToken);

        Assert.Equal([1, 2], customs!.Lines.Select(l => l.LineNumber));
        Assert.Null(await service.GetAsync(2, TestContext.Current.CancellationToken));
    }

    private static JobCustomsCommodity Line(int number) => new()
    {
        JobId = 1, LineNumber = number, Description = "Socks", QuantityUnits = "PCS", Currency = "NZD",
        CountryOfManufacture = "NZ"
    };

    private async Task SeedAsync(int status, int speed, int? amount)
    {
        await using var context = _db.CreateContext();
        context.TucJobTypes.AddRange(Speed(InternationalSpeed, true), Speed(DomesticSpeed, false));
        var job = JobSeedBuilders.CreateJobWithAmounts(1, "J1", amount);
        job.UcjbStatus = status;
        job.UcjbSpeed = speed;
        context.TucJobs.Add(job);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static TucJobType Speed(int id, bool international) => new()
    {
        UcjtId = id, UcjtName = $"Speed {id}", CreatedBy = "test", LastModifiedBy = "test",
        InternationalService = international
    };

    private async Task ChangeAsync(Action<TucJob> change)
    {
        await using var context = _db.CreateContext();
        var job = await context.TucJobs.AsTracking()
            .SingleAsync(j => j.UcjbId == 1, TestContext.Current.CancellationToken);
        change(job);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
