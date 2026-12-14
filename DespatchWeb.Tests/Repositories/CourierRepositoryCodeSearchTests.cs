using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using DespatchWeb.Repositories;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;

namespace DespatchWeb.Tests.Repositories;

public class CourierRepositoryCodeSearchTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly ITenantInfoService _infoService = Substitute.For<ITenantInfoService>();
    private readonly FakeTenantClock _clock = new(TestDates.Now);

    public CourierRepositoryCodeSearchTests()
    {
        _infoService.GetTenantTimeZone().Returns("New Zealand Standard Time");
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private static TucCourier Courier(int id, string code, string name) => new()
    {
        UccrId = id, Code = code, UccrName = name, UccrSurname = $"S{id}", UccrEmail = "c@t.com", UccrMobile = "1",
        Active = true, Created = TestDates.Now, CreatedBy = "T", LastModified = TestDates.Now, LastModifiedBy = "T"
    };

    private async Task<CourierRepository> SeedRepositoryAsync()
    {
        await using (var seed = _db.CreateContext())
        {
            // 60 couriers whose codes sort before "3" as text and which all contain a "3": more than the result cap.
            seed.TucCouriers.AddRange(Enumerable.Range(0, 60).Select(i => Courier(100 + i, $"1{i:000}", "Driver3")));
            seed.TucCouriers.Add(Courier(1, "3", "Target"));
            seed.TucCouriers.Add(Courier(2, "30", "Prefix"));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var context = _db.CreateContext();
        return new CourierRepository(SqliteTestDatabase.CreateFactoryMock(context), _infoService, _clock,
            Substitute.For<IClearListEnvelopeService>(), new MemoryCache(new MemoryCacheOptions()));
    }

    [Theory]
    [InlineData("3")]
    [InlineData("#3")]
    [InlineData(" # 3 ")]
    [InlineData("##3")]
    public async Task AllActiveCouriers_NumericTerm_ListsTheExactCodeFirstEvenBeyondTheResultCap(string term)
    {
        var repository = await SeedRepositoryAsync();

        var results = await repository.AllActiveCouriersAsync(term);

        Assert.Equal(1, results[0].Id);
        Assert.Equal(2, results[1].Id);
    }

    [Fact]
    public async Task AllActiveCouriers_ReturnsTheCodeSoCallersNeedNotParseTheLabel()
    {
        var repository = await SeedRepositoryAsync();

        var results = await repository.AllActiveCouriersAsync("3");

        Assert.Equal("3", Assert.IsType<DespatchWeb.Models.CourierSuggestion>(results[0]).Code);
    }

    [Theory]
    [InlineData("_")]
    [InlineData("%")]
    [InlineData("[")]
    public async Task AllActiveCouriers_LikeWildcardsInTheTerm_AreTreatedLiterally(string term)
    {
        var repository = await SeedRepositoryAsync();

        var results = await repository.AllActiveCouriersAsync(term);

        Assert.Empty(results);
    }
}
