using DespatchWeb.EntityClasses;
using DespatchWeb.Helpers;

namespace DespatchWeb.Tests.Helpers;

public class ReturnLinksTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private static TucJob Job(int id, int? infoParent = null, string? ourRef = null) => new()
    {
        UcjbId = id, UcjbNumber = $"E{id}", InformationParentId = infoParent, UcjbOurRef = ourRef
    };

    private async Task SeedLiveAsync()
    {
        await using var context = _db.CreateContext();
        context.TucJobs.AddRange(
            Job(100),
            Job(101, 100, "Return of E100"),
            Job(102, 100, "Return of E100"),
            Job(200),
            Job(201, 200, "Split of E200"),
            Job(300));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TheOutboundGetsItsReturns()
    {
        await SeedLiveAsync();
        await using var context = _db.CreateContext();

        var ids = await ReturnLinks.JobIdsAsync(context, 100, [100], TestContext.Current.CancellationToken);

        Assert.Equal([101, 102], ids.Order());
    }

    [Fact]
    public async Task AReturnGetsItsOutboundAndTheOtherReturnsOfIt()
    {
        await SeedLiveAsync();
        await using var context = _db.CreateContext();

        var ids = await ReturnLinks.JobIdsAsync(context, 101, [101], TestContext.Current.CancellationToken);

        Assert.Equal([100, 102], ids.Order());
    }

    [Fact]
    public async Task AnInformationParentThatIsNotAReturnLinksNothing()
    {
        await SeedLiveAsync();
        await using var context = _db.CreateContext();

        Assert.Empty(await ReturnLinks.JobIdsAsync(context, 200, [200], TestContext.Current.CancellationToken));
        Assert.Empty(await ReturnLinks.JobIdsAsync(context, 201, [201], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AnUnlinkedJobLinksNothing()
    {
        await SeedLiveAsync();
        await using var context = _db.CreateContext();

        Assert.Empty(await ReturnLinks.JobIdsAsync(context, 300, [300], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ArchivedJobsLinkToEachOtherTheSameWay()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobArchives.AddRange(
                new TucJobArchive {UcjbId = 400, UcjbNumber = "A400"},
                new TucJobArchive {UcjbId = 401, UcjbNumber = "A401", InformationParentId = 400, UcjbOurRef = "Return of A400"});
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = _db.CreateContext();

        Assert.Equal([401], await ReturnLinks.JobIdsAsync(read, 400, [400], TestContext.Current.CancellationToken));
        Assert.Equal([400], await ReturnLinks.JobIdsAsync(read, 401, [401], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AReturnLinksToItsOutboundAcrossTheLiveAndArchiveTables()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobArchives.Add(new TucJobArchive {UcjbId = 500, UcjbNumber = "A500"});
            context.TucJobs.Add(Job(501, 500, "Return of A500"));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = _db.CreateContext();

        Assert.Equal([500], await ReturnLinks.JobIdsAsync(read, 501, [501], TestContext.Current.CancellationToken));
        Assert.Equal([501], await ReturnLinks.JobIdsAsync(read, 500, [500], TestContext.Current.CancellationToken));
    }
}
