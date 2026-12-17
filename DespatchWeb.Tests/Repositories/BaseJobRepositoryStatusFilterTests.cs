using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Repositories;
using Microsoft.EntityFrameworkCore;

namespace DespatchWeb.Tests.Repositories;

/// <summary>
/// The job list's category tabs filter in SQL, and must agree with the stats header that counts them —
/// a job the header calls Done has to be on the Done tab, and nowhere else.
/// </summary>
public class BaseJobRepositoryStatusFilterTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly DespatchContext _context;

    public BaseJobRepositoryStatusFilterTests()
    {
        _context = _db.CreateContext();
        _context.TucJobs.AddRange(
            Job(1, JobStatus.Completed),
            Job(2, JobStatus.PickedUp, done: true),
            Job(3, JobStatus.Dispatched, completedTime: new DateTime(2024, 6, 15, 9, 0, 0)),
            Job(4, JobStatus.Undeliverable, done: true),
            Job(5, JobStatus.Completed, isVoid: true),
            Job(6, JobStatus.New),
            Job(7, JobStatus.New, isVoid: true));
        _context.SaveChanges();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _context.DisposeAsync();
        await _db.DisposeAsync();
    }

    [Fact]
    public async Task ApplyStatusFilter_Delivered_MatchesEveryJobTheHeaderCountsAsDone()
    {
        var ids = await FilteredIds("delivered");

        Assert.Equal([1, 2, 3], ids);
    }

    [Fact]
    public async Task ApplyStatusFilter_InProgress_IsEverythingDeliveredIsNot()
    {
        var ids = await FilteredIds("in-progress");

        Assert.Equal([4, 5, 6, 7], ids);
    }

    [Fact]
    public async Task ApplyStatusFilter_NeedsDispatch_MatchesEveryJobTheHeaderCountsAsUnassigned()
    {
        var ids = await FilteredIds("needs-dispatch");

        // The voided job (7) is in no header bucket, so the Unassigned tab must not list it either
        Assert.Equal([4, 6], ids);
    }

    [Theory]
    [InlineData(false, false, "DESWEB_qryDespatch")]
    [InlineData(false, true, "DESWEB_qryDespatchAll")]
    [InlineData(true, false, "DESWEB_qry_Despatch_Job_View_Filters")]
    [InlineData(true, true, "DESWEB_qry_Despatch_Job_View_FiltersAll")]
    public void DespatchViewName_PicksTheFinishedInclusiveViewOnlyWhenAsked(
        bool isUsTenant, bool includeFinished, string expected)
    {
        Assert.Equal(expected, BaseJobRepository.DespatchViewName(isUsTenant, includeFinished));
    }

    private const string QuoteExclusion = "NOT EXISTS (SELECT 1 FROM dbo.tucJobStatus qs WHERE qs.ucjsID = v.ucjsId AND qs.ucjsName = N'Quote')";

    [Fact]
    public void FilteredJobIdsSql_LiveViewsAreLeftAsTheyAre_BecauseTheyAlreadyDropQuotes()
    {
        Assert.Equal("SELECT DISTINCT UcjbId FROM DESWEB_qryDespatch v",
            BaseJobRepository.FilteredJobIdsSql("DESWEB_qryDespatch", includeFinished: false, null));
        Assert.Equal("SELECT DISTINCT UcjbId FROM DESWEB_qryDespatch v WHERE ((a = 1) OR (b = 2))",
            BaseJobRepository.FilteredJobIdsSql("DESWEB_qryDespatch", includeFinished: false, "(a = 1) OR (b = 2)"));
    }

    [Fact]
    public void FilteredJobIdsSql_TheFinishedInclusiveScopeDropsQuotes_WhichTheAllViewsKeep()
    {
        Assert.Equal($"SELECT DISTINCT UcjbId FROM DESWEB_qry_Despatch_Job_View_FiltersAll v WHERE {QuoteExclusion}",
            BaseJobRepository.FilteredJobIdsSql("DESWEB_qry_Despatch_Job_View_FiltersAll", includeFinished: true, null));
        Assert.Equal($"SELECT DISTINCT UcjbId FROM DESWEB_qryDespatchAll v WHERE ((a = 1) OR (b = 2)) AND {QuoteExclusion}",
            BaseJobRepository.FilteredJobIdsSql("DESWEB_qryDespatchAll", includeFinished: true, "(a = 1) OR (b = 2)"));
    }

    private async Task<List<int>> FilteredIds(string statusFilter) =>
        await BaseJobRepository.ApplyStatusFilter(_context.TucJobs, statusFilter)
            .Select(j => j.UcjbId)
            .OrderBy(id => id)
            .ToListAsync(TestContext.Current.CancellationToken);

    private static TucJob Job(int id, JobStatus status, bool done = false, bool isVoid = false,
        DateTime? completedTime = null) => new()
    {
        UcjbId = id,
        UcjbNumber = $"JOB{id:D3}",
        UcjbStatus = (int)status,
        UcjbJobDone = done,
        UcjbVoid = isVoid,
        UcjbComplTime = completedTime
    };
}
