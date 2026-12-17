using DespatchWeb.EntityClasses;
using DespatchWeb.Interfaces;
using DespatchWeb.Repositories;
using NSubstitute;

namespace DespatchWeb.Tests.Repositories;

public class JobRepositorySpeedColoursTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private JobRepository Repository() => new(
        _db.CreateFactoryMock(), Substitute.For<ITenantInfoService>(), new FakeTenantClock(TestDates.Now), Substitute.For<IClearListEnvelopeService>(),
        Substitute.For<ICreateJobService>(), Substitute.For<ICourierRepository>(), Substitute.For<ISuburbResolver>());

    private static TucJobType Speed(int id, string? colour) => new()
    {
        UcjtId = id, UcjtName = $"Speed {id}", UcjtCode = $"S{id}", ShortName = $"S{id}", UcjtDescription = "d", JobLetter = "S",
        DispatchColour = colour, CreatedBy = "t", LastModifiedBy = "t", Created = TestDates.Now, LastModified = TestDates.Now,
    };

    [Fact]
    public async Task GetSpeedColoursAsync_ReturnsOnlySpeedsWithAColour()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobTypes.AddRange(Speed(1, "teal"), Speed(2, null), Speed(3, "  "), Speed(4, "grape"));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var colours = await Repository().GetSpeedColoursAsync();

        Assert.Equal([(1, "teal"), (4, "grape")], colours.OrderBy(c => c.SpeedId).Select(c => (c.SpeedId, c.Colour)));
    }
}
