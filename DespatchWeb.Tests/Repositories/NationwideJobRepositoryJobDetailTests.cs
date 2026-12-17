using DeliverDifferent.AgentAlerts.Rendering;
using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using DespatchWeb.Repositories;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace DespatchWeb.Tests.Repositories;

public class NationwideJobRepositoryJobDetailTests : IAsyncDisposable
{
    private readonly DespatchContext _context;
    private readonly SqliteTestDatabase _db = new();
    private readonly NationwideJobRepository _repository;

    public NationwideJobRepositoryJobDetailTests()
    {
        _context = _db.CreateContext();
        var tenantInfo = Substitute.For<ITenantInfoService>();
        _repository = new NationwideJobRepository(SqliteTestDatabase.CreateFactoryMock(_context), tenantInfo,
            new FakeTenantClock(TestDates.Now), Substitute.For<IClearListEnvelopeService>(),
            Substitute.For<IInboundAgentLinkService>(), Substitute.For<IAgentComplianceBadgeService>());
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _context.DisposeAsync();
        await _db.DisposeAsync();
    }

    [Fact]
    public async Task Job_detail_carries_the_pickup_and_delivery_city_and_zip()
    {
        _context.TucJobs.Add(new TucJob
        {
            UcjbId = 55, UcjbNumber = "J55", FromAirportId = 3,
            PickupAddressLine1 = "1 Secret Street", PickupAddressLine5 = "St Louis", PickupAddressLine6 = "MO", PickupAddressLine7 = "63101",
            DeliveryAddressLine1 = "2 Private Road", DeliveryAddressLine5 = "Chicago", DeliveryAddressLine6 = "IL", DeliveryAddressLine7 = "60601"
        });
        await _context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var detail = await _repository.GetJobDetailsAsync(55);

        Assert.Equal("St Louis", detail.FromCity);
        Assert.Equal("Chicago", detail.ToCity);
        Assert.Equal("MO", detail.FromState);
        Assert.Equal("IL", detail.ToState);
        Assert.Equal("63101", detail.FromZipCode);
        Assert.Equal("60601", detail.ToZipCode);
    }
}
