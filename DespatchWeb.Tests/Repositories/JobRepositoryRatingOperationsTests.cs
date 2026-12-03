using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using DespatchWeb.Repositories;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace DespatchWeb.Tests.Repositories;

/// <summary>
/// Tests for the RatedManually guard in JobRepository.RatingOperations — a manually-priced job
/// must never be silently overwritten by an automatic re-rate, regardless of caller. The "not
/// manually rated" path isn't exercised here since it requires the SQL Server rating stored
/// procs, which aren't available against the SQLite test database; if the guard failed to skip,
/// these tests would instead throw when hitting that unavailable stored proc call.
/// </summary>
public class JobRepositoryRatingOperationsTests : JobRepositoryTestBase
{

    public JobRepositoryRatingOperationsTests() : base(1)
    {
    }

    [Fact]
    public async Task RateJobUsAsync_JobIsRatedManually_SkipsUpdate()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 100, UcjbNumber = "JOB100", UcjbAmount = 50m, RatedManually = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        // If the guard didn't fire, this would fall through to the rating stored proc, which
        // isn't available against SQLite and would throw.
        await repository.RateJobUsAsync(new RateJobUsDto { JobId = 100, IsPrebook = false });

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([100], TestContext.Current.CancellationToken);
        Assert.Equal(50m, job!.UcjbAmount);
    }

    [Fact]
    public async Task StoreMeasuredMilesAsync_WritesMilesAndRouteKey()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob { UcjbId = 300, UcjbNumber = "JOB300", TotalDistance = 12m });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().StoreMeasuredMilesAsync(
            new RateJobUsDto { JobId = 300, TotalMiles = 100m, MilesRouteKey = "key-1" });

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([300], TestContext.Current.CancellationToken);
        Assert.Equal(100m, job!.TotalDistance);
        Assert.Equal("key-1", job.TotalDistanceRouteKey);
    }

    [Fact]
    public async Task StoreMeasuredMilesAsync_NeverOverwritesManualMiles()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 301, UcjbNumber = "JOB301", TotalDistance = 92m, TotalDistanceIsManual = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().StoreMeasuredMilesAsync(
            new RateJobUsDto { JobId = 301, TotalMiles = 100m, MilesRouteKey = "key-1" });

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([301], TestContext.Current.CancellationToken);
        Assert.Equal(92m, job!.TotalDistance);
        Assert.Null(job.TotalDistanceRouteKey);
    }

    [Fact]
    public async Task StoreMeasuredMilesAsync_LeavesSplitLegAllocatedMilesAlone()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 302, UcjbNumber = "JOB302A", ParentId = 299, TotalDistance = 40m
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().StoreMeasuredMilesAsync(
            new RateJobUsDto { JobId = 302, TotalMiles = 100m, MilesRouteKey = "key-1" });

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([302], TestContext.Current.CancellationToken);
        Assert.Equal(40m, job!.TotalDistance);
        Assert.Null(job.TotalDistanceRouteKey);
    }

    [Fact]
    public async Task SetManualMilesAsync_StoresMilesFlagsManualAndRecordsReasonInJourney()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 310, UcjbNumber = "JOB310", TotalDistance = 100m, TotalDistanceRouteKey = "key-1"
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().SetManualMilesAsync(310, 92m, "Customer agreed shortest route");

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([310], TestContext.Current.CancellationToken);
        Assert.Equal(92m, job!.TotalDistance);
        Assert.True(job.TotalDistanceIsManual);
        Assert.Null(job.TotalDistanceRouteKey);

        var entry = Assert.Single(verifyContext.JobDeliveryJourneys.Where(j => j.JobId == 310));
        Assert.Equal("PricingMiles", entry.FieldName);
        Assert.Equal("100 (calculated)", entry.OldValue);
        Assert.Equal("92 (manual)", entry.NewValue);
        Assert.Equal("Customer agreed shortest route", entry.Comments);
    }

    [Fact]
    public async Task SetManualMilesAsync_NullMiles_RevertsToCalculatedAndForcesRemeasure()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 311, UcjbNumber = "JOB311", TotalDistance = 92m, TotalDistanceIsManual = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().SetManualMilesAsync(311, null, "Entered in error");

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([311], TestContext.Current.CancellationToken);
        Assert.False(job!.TotalDistanceIsManual);
        Assert.Null(job.TotalDistanceRouteKey);
        Assert.Null(job.TotalDistance);

        var entry = Assert.Single(verifyContext.JobDeliveryJourneys.Where(j => j.JobId == 311));
        Assert.Equal("92 (manual)", entry.OldValue);
        Assert.Equal("Calculated", entry.NewValue);
    }

    [Fact]
    public async Task SetManualMilesAsync_ZeroMiles_IsStoredAsAnExplicitValue()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob { UcjbId = 312, UcjbNumber = "JOB312", TotalDistance = 40m });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().SetManualMilesAsync(312, 0m, "Same-site move");

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([312], TestContext.Current.CancellationToken);
        Assert.Equal(0m, job!.TotalDistance);
        Assert.True(job.TotalDistanceIsManual);
    }

    [Fact]
    public async Task SetManualMilesAsync_SplitLeg_IsRejectedAndLeavesTheLegUntouched()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 314, UcjbNumber = "JOB314A", ParentId = 313, TotalDistance = 40m
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateRepository().SetManualMilesAsync(314, 10m, "Trying a leg"));

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([314], TestContext.Current.CancellationToken);
        Assert.Equal(40m, job!.TotalDistance);
        Assert.False(job.TotalDistanceIsManual);
        Assert.Empty(verifyContext.JobDeliveryJourneys.Where(j => j.JobId == 314));
    }

    [Fact]
    public async Task SetManualMilesAsync_ArchivedJob_UpdatesArchiveAndWritesArchiveJourney()
    {
        await using (var context = CreateContext())
        {
            context.TucJobArchives.Add(new TucJobArchive
            {
                UcjbId = 315, UcjbNumber = "ARCH315", TotalDistance = 50m
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().SetManualMilesAsync(315, 45m, "Corrected after delivery");

        await using var verifyContext = CreateContext();
        var archived = await verifyContext.TucJobArchives.FindAsync([315], TestContext.Current.CancellationToken);
        Assert.Equal(45m, archived!.TotalDistance);
        Assert.True(archived.TotalDistanceIsManual);
        Assert.Single(verifyContext.JobDeliveryJourneyArchives.Where(j => j.JobId == 315));
    }

    [Fact]
    public async Task SetManualMilesAsync_ArchivedJob_RevertToCalculated_KeepsStoredDistanceAndClearsManualFlag()
    {
        await using (var context = CreateContext())
        {
            context.TucJobArchives.Add(new TucJobArchive
            {
                UcjbId = 316, UcjbNumber = "ARCH316", TotalDistance = 92m, TotalDistanceIsManual = true,
                TotalDistanceRouteKey = "key-1"
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await CreateRepository().SetManualMilesAsync(316, null, "Entered in error");

        await using var verifyContext = CreateContext();
        var archived = await verifyContext.TucJobArchives.FindAsync([316], TestContext.Current.CancellationToken);
        Assert.Equal(92m, archived!.TotalDistance);
        Assert.False(archived.TotalDistanceIsManual);
        Assert.Null(archived.TotalDistanceRouteKey);
    }

    [Fact]
    public async Task SetManualMilesAsync_UnknownJob_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateRepository().SetManualMilesAsync(999, 10m, "No such job"));
    }

    [Fact]
    public async Task RateJobUsAsync_PrebookJobIsRatedManually_SkipsUpdate()
    {
        await using (var context = CreateContext())
        {
            context.TucJobBookings.Add(new TucJobBooking
            {
                UcbkId = 200, UcbkJobNumber = "BK-200", UcbkAmount = 75m, RatedManually = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.RateJobUsAsync(new RateJobUsDto { JobId = 200, IsPrebook = true });

        await using var verifyContext = CreateContext();
        var booking = await verifyContext.TucJobBookings.FindAsync([200], TestContext.Current.CancellationToken);
        Assert.Equal(75m, booking!.UcbkAmount);
    }

    [Fact]
    public async Task UpdateUrgentJobRateAsync_ActiveJobRatedManually_SkipsUpdate()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 100, UcjbNumber = "JOB100", UcjbAmount = 50m, RatedManually = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.UpdateUrgentJobRateAsync(100, 999m, JobType.Active);

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([100], TestContext.Current.CancellationToken);
        Assert.Equal(50m, job!.UcjbAmount);
    }

    [Fact]
    public async Task UpdateUrgentJobRateAsync_RecurringJobRatedManually_SkipsUpdate()
    {
        await using (var context = CreateContext())
        {
            context.TucJobBookings.Add(new TucJobBooking
            {
                UcbkId = 200, UcbkJobNumber = "BK-200", UcbkAmount = 75m, RatedManually = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.UpdateUrgentJobRateAsync(200, 999m, JobType.Recurring);

        await using var verifyContext = CreateContext();
        var booking = await verifyContext.TucJobBookings.FindAsync([200], TestContext.Current.CancellationToken);
        Assert.Equal(75m, booking!.UcbkAmount);
    }

    [Fact]
    public async Task UpdateUrgentJobRateAsync_ArchivedJobRatedManually_SkipsUpdate()
    {
        await using (var context = CreateContext())
        {
            context.TucJobArchives.Add(new TucJobArchive
            {
                UcjbId = 300, UcjbNumber = "ARCH300", UcjbAmount = 95m, RatedManually = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.UpdateUrgentJobRateAsync(300, 999m, JobType.Archived);

        await using var verifyContext = CreateContext();
        var archived = await verifyContext.TucJobArchives.FindAsync([300], TestContext.Current.CancellationToken);
        Assert.Equal(95m, archived!.UcjbAmount);
    }

    [Fact]
    public async Task SetJobRatedManuallyAsync_ActiveJob_SetsFlag()
    {
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 100, UcjbNumber = "JOB100", UcjbAmount = 50m, RatedManually = false
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.SetJobRatedManuallyAsync(100, isBooking: false, ratedManually: true);

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([100], TestContext.Current.CancellationToken);
        Assert.True(job!.RatedManually);
    }

    [Fact]
    public async Task SetJobRatedManuallyAsync_CanClearFlagBackToFalse()
    {
        // Used by the Recalculate button / bulk recalculate upload — a deliberate re-rate
        // clears the flag so the job is left as system-rated.
        await using (var context = CreateContext())
        {
            context.TucJobs.Add(new TucJob
            {
                UcjbId = 100, UcjbNumber = "JOB100", UcjbAmount = 50m, RatedManually = true
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.SetJobRatedManuallyAsync(100, isBooking: false, ratedManually: false);

        await using var verifyContext = CreateContext();
        var job = await verifyContext.TucJobs.FindAsync([100], TestContext.Current.CancellationToken);
        Assert.False(job!.RatedManually);
    }

    [Fact]
    public async Task SetJobRatedManuallyAsync_Booking_SetsFlagOnBookingTable()
    {
        await using (var context = CreateContext())
        {
            context.TucJobBookings.Add(new TucJobBooking
            {
                UcbkId = 200, UcbkJobNumber = "BK-200", UcbkAmount = 75m, RatedManually = false
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.SetJobRatedManuallyAsync(200, isBooking: true, ratedManually: true);

        await using var verifyContext = CreateContext();
        var booking = await verifyContext.TucJobBookings.FindAsync([200], TestContext.Current.CancellationToken);
        Assert.True(booking!.RatedManually);
    }

    [Fact]
    public async Task SetJobRatedManuallyAsync_NoLiveJob_FallsBackToArchive()
    {
        await using (var context = CreateContext())
        {
            context.TucJobArchives.Add(new TucJobArchive
            {
                UcjbId = 300, UcjbNumber = "ARCH300", UcjbAmount = 95m, RatedManually = false
            });
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var repository = CreateRepository();

        await repository.SetJobRatedManuallyAsync(300, isBooking: false, ratedManually: true);

        await using var verifyContext = CreateContext();
        var archived = await verifyContext.TucJobArchives.FindAsync([300], TestContext.Current.CancellationToken);
        Assert.True(archived!.RatedManually);
    }
}
