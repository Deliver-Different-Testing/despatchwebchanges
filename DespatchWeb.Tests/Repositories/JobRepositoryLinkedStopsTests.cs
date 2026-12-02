using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;

namespace DespatchWeb.Tests.Repositories;

public class JobRepositoryLinkedStopsTests : JobRepositoryTestBase
{
    private const int StopRelationship = 13;

    public JobRepositoryLinkedStopsTests() : base(1)
    {
    }

    [Fact]
    public async Task GetLinkedStopsAsync_ListsLiveStopsInCreationOrderAndSkipsVoidedAndOtherLinks()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.AddRange(
                Job(1),
                Job(3, parentId: 1, relationship: StopRelationship, address: "3 Third St"),
                Job(2, parentId: 1, relationship: StopRelationship, address: "2 Second St"),
                Job(4, parentId: 1, relationship: StopRelationship, voided: true),
                Job(5, parentId: 1, relationship: 4),
                Job(6, parentId: 99, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1);

        Assert.Equal([2, 3], stops.Select(s => s.JobId));
        Assert.Equal([1, 2], stops.Select(s => s.StopNumber));
        Assert.Equal("2 Second St", stops[0].Address);
        Assert.Equal("JOB-002", stops[0].JobNumber);
    }

    [Fact]
    public async Task GetLinkedStopsAsync_NoStops_ReturnsEmpty()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.Add(Job(1));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Empty(await CreateRepository().GetLinkedStopsAsync(1));
    }

    [Fact]
    public async Task GetLinkedStopsAsync_Archived_ReadsTheArchiveTables()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobArchives.AddRange(
                ArchivedJob(1),
                ArchivedJob(2, parentId: 1, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var stops = await CreateRepository().GetLinkedStopsAsync(1, true);

        Assert.Single(stops);
        Assert.Equal(2, stops[0].JobId);
    }

    private static TucJob Job(int id, int? parentId = null, int? relationship = null, bool voided = false,
        string? address = null) =>
        new()
        {
            UcjbId = id,
            UcjbNumber = $"JOB-{id:D3}",
            UcjbDate = TestDates.Now.Date,
            UcjbTime = TestDates.Now.Date.AddHours(9),
            UcjbStatus = voided ? (int)JobStatus.Void : (int)JobStatus.New,
            UcjbVoid = voided,
            UcjbToAddr = address,
            ParentId = parentId,
            JobRelationshipTypeId = relationship
        };

    private static TucJobArchive ArchivedJob(int id, int? parentId = null, int? relationship = null) =>
        new()
        {
            UcjbId = id,
            UcjbNumber = $"JOB-{id:D3}",
            UcjbDate = TestDates.Now.Date,
            UcjbTime = TestDates.Now.Date.AddHours(9),
            UcjbStatus = (int)JobStatus.New,
            ParentId = parentId,
            JobRelationshipTypeId = relationship
        };
}
