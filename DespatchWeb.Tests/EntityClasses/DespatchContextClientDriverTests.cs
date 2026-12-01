using DespatchWeb.Constants;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Filters;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.RequestModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DespatchWeb.Tests.EntityClasses;

/// <summary>
/// Client Driver (ClientType 7): a customer dispatching its own fleet. Fenced to its agent like a network partner,
/// and its couriers never take tenant work (AllocationRules) or appear on tenant candidate lists
/// (CourierCandidateFilter).
/// </summary>
public class DespatchContextClientDriverTests : IAsyncDisposable
{
    private const int ClientDriverAgent = 77;
    private const int PartnerAgent = 88;

    private const int ClientDriverCourier = 1;
    private const int PartnerCourier = 2;
    private const int TenantCourier = 3;

    private const int ClientDriverJob = 10;
    private const int TenantJob = 11;
    private const int PartnerJob = 12;

    private readonly SqliteTestDatabase _db = new();

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DespatchContext CreateContext(ScopeContext scope)
    {
        var provider = Substitute.For<IScopeProvider>();
        provider.Scope.Returns(scope);
        return new DespatchContext(_db.Options, provider);
    }

    private static ScopeContext ClientDriverScope(int? npAgentId = ClientDriverAgent) =>
        new(ClientTypeId: (int)ClientType.ClientDriver, ClientId: 500, NpAgentId: npAgentId);

    private static ScopeContext PartnerScope() =>
        new(ClientTypeId: (int)ClientType.NetworkPartner, ClientId: null, NpAgentId: PartnerAgent);

    private static ScopeContext TenantScope() =>
        new(ClientTypeId: (int)ClientType.Tenant, ClientId: null, NpAgentId: null);

    private static TucCourier Courier(int id, int? npAgentId) => new()
    {
        UccrId = id, Code = $"C{id}", UccrName = "N", UccrSurname = $"{id}",
        UccrEmail = $"{id}@t.com", UccrMobile = $"{id}", Active = true,
        Created = TestDates.Now, CreatedBy = "T", LastModified = TestDates.Now, LastModifiedBy = "T",
        NpAgentId = npAgentId
    };

    private async Task SeedAsync()
    {
        await using var seed = _db.CreateContext();
        seed.TucAgents.AddRange(
            new TucAgent
            {
                UcagId = ClientDriverAgent, UcagName = "Acme (Client Driver)", AgentKind = AgentKinds.ClientDriver,
                CreatedBy = "T", LastModifiedBy = "T"
            },
            new TucAgent
            {
                UcagId = PartnerAgent, UcagName = "Partner", IsNetworkPartner = true, CreatedBy = "T",
                LastModifiedBy = "T"
            });
        seed.TucCouriers.AddRange(
            Courier(ClientDriverCourier, ClientDriverAgent),
            Courier(PartnerCourier, PartnerAgent),
            Courier(TenantCourier, null));
        seed.TucJobs.AddRange(
            new TucJob { UcjbId = ClientDriverJob, UcjbNumber = "CD", NpAgentId = ClientDriverAgent },
            new TucJob { UcjbId = TenantJob, UcjbNumber = "T", NpAgentId = null },
            new TucJob { UcjbId = PartnerJob, UcjbNumber = "NP", NpAgentId = PartnerAgent });
        seed.TucJobArchives.Add(new TucJobArchive { UcjbId = 20, UcjbNumber = "CD-A", NpAgentId = ClientDriverAgent });
        seed.TucJobBookings.AddRange(
            new TucJobBooking { UcbkId = 30, NpAgentId = ClientDriverAgent },
            new TucJobBooking { UcbkId = 31, NpAgentId = PartnerAgent });
        seed.TblBulkJobs.AddRange(
            new TblBulkJob { BulkJobId = 40, JobNumber = "CD-B", NpAgentId = ClientDriverAgent },
            new TblBulkJob { BulkJobId = 41, JobNumber = "NP-B", NpAgentId = PartnerAgent });
        seed.TucNotes.AddRange(
            new TucNote { NoteId = 50, NoteText = "own", NpAgentId = ClientDriverAgent },
            new TucNote { NoteId = 51, NoteText = "other", NpAgentId = PartnerAgent });
        seed.TucNoteArchives.AddRange(
            new TucNoteArchive { NoteId = 60, NoteText = "own", NpAgentId = ClientDriverAgent },
            new TucNoteArchive { NoteId = 61, NoteText = "other", NpAgentId = PartnerAgent });
        await seed.SaveChangesAsync(Ct);
    }

    // ---- row scope -------------------------------------------------------------

    [Fact]
    public async Task A_client_driver_sees_only_its_own_agent_rows_in_every_scoped_table()
    {
        await SeedAsync();
        await using var context = CreateContext(ClientDriverScope());

        Assert.Equal([ClientDriverJob], await context.TucJobs.Select(j => j.UcjbId).ToListAsync(Ct));
        Assert.Equal([20], await context.TucJobArchives.Select(j => j.UcjbId).ToListAsync(Ct));
        Assert.Equal([30], await context.TucJobBookings.Select(b => b.UcbkId).ToListAsync(Ct));
        Assert.Equal([40], await context.TblBulkJobs.Select(b => b.BulkJobId).ToListAsync(Ct));
        Assert.Equal([ClientDriverCourier], await context.TucCouriers.Select(c => c.UccrId).ToListAsync(Ct));
        Assert.Equal([50], await context.TucNotes.Select(n => n.NoteId).ToListAsync(Ct));
        Assert.Equal([60], await context.TucNoteArchives.Select(n => n.NoteId).ToListAsync(Ct));
    }

    [Fact]
    public async Task A_client_driver_without_an_agent_sees_nothing()
    {
        await SeedAsync();
        await using var context = CreateContext(ClientDriverScope(npAgentId: null));

        Assert.Empty(await context.TucJobs.ToListAsync(Ct));
        Assert.Empty(await context.TucCouriers.ToListAsync(Ct));
    }

    [Fact]
    public async Task Tenant_staff_still_see_client_driver_jobs_and_couriers_through_the_global_filter()
    {
        await SeedAsync();
        await using var context = CreateContext(TenantScope());

        Assert.Contains(ClientDriverJob, await context.TucJobs.Select(j => j.UcjbId).ToListAsync(Ct));
        Assert.Contains(ClientDriverCourier, await context.TucCouriers.Select(c => c.UccrId).ToListAsync(Ct));
    }

    [Fact]
    public async Task A_client_driver_may_book_only_for_its_own_client()
    {
        await using var context = CreateContext(ClientDriverScope());

        Assert.True(await context.IsClientBookableAsync(500));
        Assert.False(await context.IsClientBookableAsync(501));
    }

    // ---- candidate lists -------------------------------------------------------

    [Fact]
    public async Task Tenant_candidate_lists_leave_out_client_driver_couriers_but_keep_partners()
    {
        await SeedAsync();
        await using var context = CreateContext(TenantScope());

        var ids = await context.TucCouriers.ForCandidateList(context).Select(c => c.UccrId).OrderBy(i => i)
            .ToListAsync(Ct);

        Assert.Equal([PartnerCourier, TenantCourier], ids);
    }

    [Fact]
    public async Task A_client_driver_candidate_list_is_its_own_drivers()
    {
        await SeedAsync();
        await using var context = CreateContext(ClientDriverScope());

        var ids = await context.TucCouriers.ForCandidateList(context).Select(c => c.UccrId).ToListAsync(Ct);

        Assert.Equal([ClientDriverCourier], ids);
    }

    [Fact]
    public async Task Active_couriers_picker_leaves_out_client_drivers_for_tenant_staff()
    {
        await SeedAsync();
        await using (var seed = _db.CreateContext())
        {
            // The compiled picker query only lists couriers that can be reached; SMS makes all three reachable.
            await seed.TucCouriers.ExecuteUpdateAsync(s => s.SetProperty(c => c.SendJobsViaSms, true), Ct);
        }

        await using var tenant = CreateContext(TenantScope());
        await using var clientDriver = CreateContext(ClientDriverScope());

        Assert.DoesNotContain(ClientDriverCourier,
            (await tenant.GetActiveCouriersAsync(TestDates.Now)).Select(c => c.CourierId));
        Assert.Equal([ClientDriverCourier],
            (await clientDriver.GetActiveCouriersAsync(TestDates.Now)).Select(c => c.CourierId));
    }

    // ---- allocation rules ------------------------------------------------------

    [Theory]
    [InlineData(ClientDriverCourier, ClientDriverJob, null)]
    [InlineData(ClientDriverCourier, TenantJob, AllocationRules.ClientDriverCourierRefusal)]
    [InlineData(ClientDriverCourier, PartnerJob, AllocationRules.ClientDriverCourierRefusal)]
    [InlineData(TenantCourier, ClientDriverJob, AllocationRules.ClientDriverJobRefusal)]
    [InlineData(PartnerCourier, ClientDriverJob, AllocationRules.ClientDriverJobRefusal)]
    [InlineData(TenantCourier, TenantJob, null)]
    [InlineData(PartnerCourier, PartnerJob, null)]
    [InlineData(TenantCourier, PartnerJob, null)]
    public async Task Tenant_staff_allocation_follows_the_client_driver_rules(int courierId, int jobId, string? refusal)
    {
        await SeedAsync();
        await using var context = CreateContext(TenantScope());

        Assert.Equal(refusal, await AllocationRules.RefusalAsync(context, [jobId], courierId, cancellationToken: Ct));
    }

    [Theory]
    [InlineData(TenantCourier, StatusCodes.Status409Conflict)]
    [InlineData(ClientDriverCourier, null)]
    public async Task The_allocation_filter_answers_409_before_the_action_runs(int courierId, int? status)
    {
        await SeedAsync();
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(_db.CreateFactoryMock()).BuildServiceProvider()
        };
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var arguments = new Dictionary<string, object?>
        {
            ["data"] = new AllocateJobsToCourierRequest { JobIds = [ClientDriverJob], CourierId = courierId }
        };
        var context = new ActionExecutingContext(actionContext, [], arguments!, controller: null!);
        var ran = false;

        await new RequireAllocationAttribute("data.JobIds", "data.CourierId").OnActionExecutionAsync(context, () =>
        {
            ran = true;
            return Task.FromResult(new ActionExecutedContext(actionContext, [], controller: null!));
        });

        Assert.Equal(status, (context.Result as ObjectResult)?.StatusCode);
        Assert.Equal(status is null, ran);
    }

    [Fact]
    public async Task One_foreign_job_in_a_batch_refuses_the_whole_allocation()
    {
        await SeedAsync();
        await using var context = CreateContext(TenantScope());

        Assert.Equal(AllocationRules.ClientDriverCourierRefusal,
            await AllocationRules.RefusalAsync(context, [ClientDriverJob, TenantJob], ClientDriverCourier,
                cancellationToken: Ct));
    }

    [Fact]
    public async Task A_client_driver_caller_cannot_allocate_another_agents_courier()
    {
        await SeedAsync();
        await using var context = CreateContext(ClientDriverScope());

        Assert.Equal(AllocationRules.ClientDriverCourierRefusal,
            await AllocationRules.RefusalAsync(context, [ClientDriverJob], TenantCourier, cancellationToken: Ct));
        Assert.Null(
            await AllocationRules.RefusalAsync(context, [ClientDriverJob], ClientDriverCourier, cancellationToken: Ct));
    }

    [Fact]
    public async Task Archived_and_recurring_jobs_follow_the_same_rules()
    {
        await SeedAsync();
        await using var context = CreateContext(TenantScope());

        Assert.Equal(AllocationRules.ClientDriverJobRefusal,
            await AllocationRules.RefusalAsync(context, [20], TenantCourier, archived: true, cancellationToken: Ct));
        Assert.Equal(AllocationRules.ClientDriverJobRefusal,
            await AllocationRules.BookingRefusalAsync(context, 30, TenantCourier, Ct));
        Assert.Null(await AllocationRules.BookingRefusalAsync(context, 30, ClientDriverCourier, Ct));
        Assert.Equal(AllocationRules.ClientDriverCourierRefusal,
            await AllocationRules.BookingRefusalAsync(context, 31, ClientDriverCourier, Ct));
    }
}
