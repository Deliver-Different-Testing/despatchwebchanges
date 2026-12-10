using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Interfaces;
using DespatchWeb.Repositories;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace DespatchWeb.Tests.Repositories;

public class JobRepositoryCourierMoveToTodayTests : IAsyncDisposable
{
    private const int JobId = 10;
    private const int CourierId = 7;
    private const int StaffId = 99;

    private readonly SqliteTestDatabase _db = new();
    private readonly FakeTenantClock _clock = new(TestDates.Now);
    private DateTime Today => _clock.TenantToday;

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private JobRepository CreateRepository() => new(
        _db.CreateFactoryMock(),
        Substitute.For<ITenantInfoService>(),
        _clock,
        Substitute.For<IClearListEnvelopeService>(),
        Substitute.For<ICreateJobService>(),
        Substitute.For<ICourierRepository>(),
        Substitute.For<ISuburbResolver>());

    private async Task Seed(Action<TucJob>? configure = null)
    {
        var job = new TucJob
        {
            UcjbId = JobId, UcjbNumber = "J10", UcjbStatus = (int)JobStatus.Dispatched, UcjbCourierId = CourierId,
            UcjbDate = Today.AddDays(1)
        };
        configure?.Invoke(job);
        await using var context = _db.CreateContext();
        context.TucCouriers.Add(new TucCourier { UccrId = CourierId, Code = "C9", UccrName = "Kunal", UccrSurname = "S", UccrEmail = "k@t.com", UccrMobile = "9", Created = TestDates.Now, CreatedBy = "T", LastModified = TestDates.Now, LastModifiedBy = "T", Active = true });
        context.TucStaffs.Add(new TucStaff { UcstId = StaffId, UcstFirstName = "Voice", UcstLastName = "Agent", CreatedBy = "T", LastModifiedBy = "T", UcstActive = true });
        context.TucJobs.Add(job);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<TucJob> Reload()
    {
        await using var context = _db.CreateContext();
        return await context.TucJobs.AsNoTracking().SingleAsync(j => j.UcjbId == JobId, TestContext.Current.CancellationToken);
    }

    private Task<CourierMoveOutcome> Move() =>
        CreateRepository().MoveJobToTodayForCourierAsync(JobId, CourierId, StaffId, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Move_OfAJobDatedTomorrow_SetsTodaysDate_AndKeepsReadyAndDeliverByTimesOfDay()
    {
        var readyTomorrow = Today.AddDays(1).AddHours(8).AddMinutes(30);
        var deliverTomorrow = Today.AddDays(1).AddHours(11);
        await Seed(j => { j.PickUpTime = readyTomorrow; j.DeliverByTime = deliverTomorrow; });

        var outcome = await Move();

        Assert.Equal(CourierMoveOutcome.Moved, outcome);
        var job = await Reload();
        Assert.Equal(Today, job.UcjbDate);
        Assert.Equal(Today.AddHours(8).AddMinutes(30), job.PickUpTime);
        Assert.Equal(Today.AddHours(11), job.DeliverByTime);
    }

    [Fact]
    public async Task Move_KeepsADeliverByThatIsOnALaterDayThanThePickup_ByTheSameOffset()
    {
        await Seed(j =>
        {
            j.UcjbDate = Today.AddDays(2);
            j.PickUpTime = Today.AddDays(2).AddHours(16);
            j.DeliverByTime = Today.AddDays(3).AddHours(9);
        });

        Assert.Equal(CourierMoveOutcome.Moved, await Move());

        var job = await Reload();
        Assert.Equal(Today, job.UcjbDate);
        Assert.Equal(Today.AddHours(16), job.PickUpTime);
        Assert.Equal(Today.AddDays(1).AddHours(9), job.DeliverByTime);
    }

    [Fact]
    public async Task Move_WithNoReadyOrDeliverByTime_OnlyMovesTheDate()
    {
        await Seed();

        Assert.Equal(CourierMoveOutcome.Moved, await Move());

        var job = await Reload();
        Assert.Equal(Today, job.UcjbDate);
        Assert.Null(job.PickUpTime);
        Assert.Null(job.DeliverByTime);
    }

    [Fact]
    public async Task Move_LeavesTheTimeOfDayColumnAndTheAssignmentAlone()
    {
        var time = new DateTime(1899, 12, 30, 14, 15, 0);
        await Seed(j => j.UcjbTime = time);

        await Move();

        var job = await Reload();
        Assert.Equal(time, job.UcjbTime);
        Assert.Equal(CourierId, job.UcjbCourierId);
        Assert.Equal((int)JobStatus.Dispatched, job.UcjbStatus);
    }

    [Fact]
    public async Task Move_OfAJobAlreadyDatedToday_IsAlreadyToday_AndChangesNothing()
    {
        await Seed(j => { j.UcjbDate = Today; j.PickUpTime = Today.AddHours(9); });

        Assert.Equal(CourierMoveOutcome.AlreadyToday, await Move());

        var job = await Reload();
        Assert.Equal(Today, job.UcjbDate);
        Assert.Equal(Today.AddHours(9), job.PickUpTime);
    }

    [Fact]
    public async Task Move_OfAJobDatedInThePast_IsUnavailable_AndNeverMovesItForward()
    {
        var yesterday = Today.AddDays(-1);
        await Seed(j => j.UcjbDate = yesterday);

        Assert.Equal(CourierMoveOutcome.Unavailable, await Move());
        Assert.Equal(yesterday, (await Reload()).UcjbDate);
    }

    public static TheoryData<string> NotMovable => new() { "otherCourier", "noCourier", "void", "done", "completed", "finished" };

    [Theory]
    [MemberData(nameof(NotMovable))]
    public async Task Move_OfAJobTheCallerDoesNotHoldOrThatIsFinished_IsUnavailable_AndChangesNothing(string reason)
    {
        await Seed(j =>
        {
            switch (reason)
            {
                case "otherCourier": j.UcjbCourierId = 55; break;
                case "noCourier": j.UcjbCourierId = null; break;
                case "void": j.UcjbVoid = true; break;
                case "done": j.UcjbJobDone = true; break;
                case "completed": j.UcjbComplTime = TestDates.Now; break;
                default: j.UcjbStatus = (int)JobStatus.Completed; break;
            }
        });

        Assert.Equal(CourierMoveOutcome.Unavailable, await Move());
        Assert.Equal(Today.AddDays(1), (await Reload()).UcjbDate);
    }

    [Fact]
    public async Task Move_OfAMissingJob_IsNotFound()
    {
        await Seed(j => j.UcjbId = JobId + 1);

        Assert.Equal(CourierMoveOutcome.NotFound, await Move());
    }

    [Fact]
    public async Task Move_RunTwice_SecondIsAlreadyToday_AndDoesNotShiftTheTimesAgain()
    {
        await Seed(j => j.PickUpTime = Today.AddDays(1).AddHours(8));

        await Move();
        var second = await Move();

        Assert.Equal(CourierMoveOutcome.AlreadyToday, second);
        Assert.Equal(Today.AddHours(8), (await Reload()).PickUpTime);
    }

    [Theory]
    [InlineData(true, false, CourierMoveOutcome.InvalidStaff)]
    [InlineData(false, true, CourierMoveOutcome.InvalidCourier)]
    public async Task Move_WhenTheCourierOrStaffIsNoLongerActive_SaysWho_AndChangesNothing(bool courierActive, bool staffActive,
        CourierMoveOutcome expected)
    {
        await Seed();
        await using (var context = _db.CreateContext())
        {
            await context.TucCouriers.Where(c => c.UccrId == CourierId)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Active, courierActive), TestContext.Current.CancellationToken);
            await context.TucStaffs.Where(st => st.UcstId == StaffId)
                .ExecuteUpdateAsync(u => u.SetProperty(st => st.UcstActive, staffActive), TestContext.Current.CancellationToken);
        }

        Assert.Equal(expected, await Move());
        Assert.Equal(Today.AddDays(1), (await Reload()).UcjbDate);
    }
}
