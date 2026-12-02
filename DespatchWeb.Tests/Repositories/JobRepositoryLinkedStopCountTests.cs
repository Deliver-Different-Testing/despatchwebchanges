using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;

namespace DespatchWeb.Tests.Repositories;

public class JobRepositoryLinkedStopCountTests : JobRepositoryTestBase
{
    private const int StopRelationship = 13;

    public JobRepositoryLinkedStopCountTests() : base(1)
    {
    }

    [Fact]
    public async Task GetJobDetailsForRatingAsync_CountsLiveLinkedStopsAndIgnoresVoidedAndOtherLinks()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.AddRange(
                Job(1),
                Job(2, parentId: 1, relationship: StopRelationship),
                Job(3, parentId: 1, relationship: StopRelationship),
                Job(4, parentId: 1, relationship: StopRelationship, voided: true),
                Job(5, parentId: 1, relationship: 4),
                Job(6, parentId: 99, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var details = await CreateRepository().GetJobDetailsForRatingAsync(1);

        Assert.Equal(2, details.ExtraStopOffs);
    }

    [Fact]
    public async Task GetJobDetailsForRatingNzAsync_Live_CountsLinkedStops()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.AddRange(Job(1), Job(2, parentId: 1, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var details = await CreateRepository().GetJobDetailsForRatingNzAsync(1, false);

        Assert.Equal(1, details.ExtraStopOffs);
    }

    [Fact]
    public async Task GetJobDetailsForRatingNzAsync_Archived_CountsLinkedStops()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobArchives.AddRange(ArchivedJob(1), ArchivedJob(2, parentId: 1, relationship: StopRelationship));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var details = await CreateRepository().GetJobDetailsForRatingNzAsync(1, true);

        Assert.Equal(1, details.ExtraStopOffs);
    }

    [Fact]
    public async Task GetJobDetailsForRatingAsync_NoLinkedStops_IsZero()
    {
        await using (var context = _db.CreateContext())
        {
            context.TucJobs.Add(Job(1));
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var details = await CreateRepository().GetJobDetailsForRatingAsync(1);

        Assert.Equal(0, details.ExtraStopOffs);
    }

    private static TucJob Job(int id, int? parentId = null, int? relationship = null, bool voided = false) =>
        new()
        {
            UcjbId = id,
            UcjbNumber = $"JOB-{id:D3}",
            UcjbDate = TestDates.Now.Date,
            UcjbTime = TestDates.Now.Date.AddHours(9),
            UcjbStatus = voided ? (int)JobStatus.Void : (int)JobStatus.New,
            UcjbVoid = voided,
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
