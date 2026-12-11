using System.Text.Json;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;

namespace DespatchWeb.Tests.Services;

/// <summary>
/// End-to-end coverage for the job-change-request service against an in-memory SQLite db.
/// The partner client and tenant-info service are stubbed; everything else runs real
/// against the same scaffolded DespatchContext that production uses.
/// </summary>
public class JobChangeRequestServiceTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly IJobCommandRepository _jobCommandRepository = Substitute.For<IJobCommandRepository>();
    private readonly DbContextOptions<DespatchContext> _options;
    private readonly IJobChangeRequestPartnerClient _partnerClient = Substitute.For<IJobChangeRequestPartnerClient>();
    private readonly JobChangePolicyService _policy = new();
    private readonly ISendToPartnerService _sendToPartner = Substitute.For<ISendToPartnerService>();
    private readonly ITenantInfoService _tenantInfo = Substitute.For<ITenantInfoService>();
    private readonly IPartnerJobLinkService _links = Substitute.For<IPartnerJobLinkService>();
    private readonly ILinkedStopMilesService _linkedStopMiles = Substitute.For<ILinkedStopMilesService>();

    public JobChangeRequestServiceTests()
    {
        // SQLite + EF rowversion mismatch: the scaffold marks UjcrRowVersion as
        // NOT NULL + IsRowVersion(). SQL Server's rowversion column autofills;
        // SQLite has no equivalent, so EF skips the property on INSERT and the
        // NOT NULL constraint blows up. TestDespatchContext below downgrades the
        // property to ValueGeneratedNever, then the interceptor fills it pre-save.
        _options = new DbContextOptionsBuilder<DespatchContext>()
            .UseSqlite(_db.Connection)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddSqliteDateDiffTranslation()
            .AddInterceptors(new RowVersionFillerInterceptor())
            .Options;

        _tenantInfo.GetStaffId().Returns(99);

        _partnerClient
            .ForwardCreateAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
                Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new PartnerForwardResult { Success = true });
        _partnerClient
            .ForwardDecisionAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<string>(),
                Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new PartnerForwardResult { Success = true });
        _partnerClient
            .ForwardAppliedAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<decimal?>(), Arg.Any<CancellationToken>())
            .Returns(new PartnerForwardResult { Success = true });

        // Default: no rate-card hit. Tests that exercise the commercial refresh path
        // re-stub this to return a concrete RateCardRate.
        _sendToPartner
            .GetRateForJobAsync(Arg.Any<int>(), Arg.Any<int>())
            .Returns(new PartnerRateForJobResponse { Source = "none" });
    }

    public async ValueTask DisposeAsync() => await _db.DisposeAsync();

    private JobChangeRequestService CreateService(ScopeContext? scope = null) =>
        new(CreateFactory(scope), _policy, _partnerClient, _sendToPartner, _tenantInfo, _jobCommandRepository, _links, _linkedStopMiles);

    private IDbContextFactory<DespatchContext> CreateFactory(ScopeContext? scope = null)
    {
        var scopeProvider = Substitute.For<IScopeProvider>();
        scopeProvider.Scope.Returns(scope ?? ScopeContext.BackgroundContext);
        var mock = Substitute.For<IDbContextFactory<DespatchContext>>();
        mock.CreateDbContext().Returns(_ => new TestDespatchContext(_options, scopeProvider));
        mock.CreateDbContextAsync(Arg.Any<CancellationToken>())
            .Returns(_ => new TestDespatchContext(_options, scopeProvider));
        return mock;
    }

    private static ScopeContext NpScope(int npAgentId) =>
        new(ClientTypeId: (int)ClientType.NetworkPartner, ClientId: null, NpAgentId: npAgentId);

    private async Task SetJobNpAgentAsync(int jobId, int? npAgentId)
    {
        await using var ctx = CreateContext();
        await ctx.TucJobs.Where(j => j.UcjbId == jobId)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.NpAgentId, npAgentId),
                TestContext.Current.CancellationToken);
    }

    private TestDespatchContext CreateContext() => new(_options);

    // Local rows await the partner, so approve/reject tests flip a locally created row to Peer origin.
    private async Task MarkPeerOriginAsync(int requestId)
    {
        await using var ctx = CreateContext();
        await ctx.TucJobChangeRequests.Where(r => r.UjcrId == requestId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UjcrOrigin, "Peer"));
    }

    [Fact]
    public async Task CreateLocalAsync_returns_error_when_job_not_found()
    {
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 999_999,
            FieldName = nameof(JobChangeField.Quantity)
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("not found", result.Message);
    }

    [Fact]
    public async Task CreateLocalAsync_returns_error_when_job_is_not_partner_job()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);
        await SeedPairingAsync();
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity)
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("inter-tenant", result.Message);
    }

    [Fact]
    public async Task CreateLocalAsync_returns_error_for_unknown_field()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = "NotARealField"
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Unknown field", result.Message);
    }

    [Fact]
    public async Task CreateLocalAsync_auto_field_applies_immediately()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Notes),
            RequestedValue = "Please leave at reception"
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotNull(result.Request);
        Assert.Equal("Applied", result.Request!.Status);
        Assert.Equal("Auto", result.Request.ApprovalMode);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal("Please leave at reception", job.UcjbNotes);
    }

    [Fact]
    public async Task CreateLocalAsync_manual_field_creates_pending_and_forwards_to_peer()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            Reason = "client added a package"
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("Pending", result.Request!.Status);
        Assert.Equal("Manual", result.Request.ApprovalMode);
        Assert.Equal("PartnerTenant", result.Request.ApprovalPartyType);

        await _partnerClient.Received(1).ForwardCreateAsync(
            Arg.Any<int>(),
            Arg.Any<Guid>(),
            result.Request.SourceRequestUuid,
            "Quantity",
            Arg.Any<string?>(),
            "5",
            "client added a package",
            "Manual",
            Arg.Any<bool>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateLocalAsync_surfaces_warning_when_peer_forward_fails_but_keeps_local_row()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        // Re-stub: peer forward fails after the local row is already saved. The caller
        // must still see Success=true (local state is consistent) but PeerForwardWarning
        // must surface the IM-side error so the dialog can warn the user.
        _partnerClient
            .ForwardCreateAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
                Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(),
                Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new PartnerForwardResult
                { Success = false, Message = "Integration Manager returned 503" });

        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            Reason = "client added a package"
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("Integration Manager returned 503", result.PeerForwardWarning);
        Assert.NotNull(result.Request);
        Assert.Equal("Pending", result.Request!.Status);

        // Local row must still be saved despite the peer-forward failure.
        await using var ctx = CreateContext();
        var savedRow = await ctx.TucJobChangeRequests
            .SingleOrDefaultAsync(r => r.UjcrSourceRequestUuid == result.Request.SourceRequestUuid,
                cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(savedRow);
        Assert.Equal(JobChangeRequestStatus.Pending, savedRow.UjcrStatus);
    }

    [Fact]
    public async Task CreateLocalAsync_rejects_duplicate_pending_request_for_same_field()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        var service = CreateService();

        var first = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5"
        }, CancellationToken.None);
        Assert.True(first.Success);

        var second = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "7"
        }, CancellationToken.None);

        Assert.False(second.Success);
        Assert.Contains("pending request", second.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ApproveAsync_packages_field_delegates_to_jobCommandRepository_with_parcels_and_weight()
    {
        await SeedJobAsync();
        var pairingId = await SeedPairingAsync();
        _sendToPartner.GetRateForJobAsync(pairingId, 1)
            .Returns(new PartnerRateForJobResponse { Source = "rate-card", RateCardRate = 200m });

        var parcels = new List<ParcelDimensions>
        {
            new() { ItemId = 7, Length = 10, Depth = 20, Height = 30, Weight = 5 }
        };
        var payload = JsonSerializer.Serialize(new { Parcels = parcels, Weight = 12.5m });

        var service = CreateService();
        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Packages),
            RequestedValue = payload
        }, CancellationToken.None);
        Assert.True(pending.Success);

        await MarkPeerOriginAsync(pending.Request!.Id);
        var approved = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);
        Assert.True(approved.Success, approved.Message);

        // The compound field deserialised and called the repository with the parcels +
        // weight from the payload. The change-request row's UjcrJobId carries the target.
        await _jobCommandRepository.Received(1).UpdatePackagesForJobAsync(
            1, Arg.Is<IReadOnlyList<ParcelDimensions>>(p => p!.Count == 1 && Math.Abs(p[0].Length.GetValueOrDefault() - 10) < 1e-9
                                                            && p[0].ItemId == null));
        await _jobCommandRepository.Received(1).UpdateJobWeightAsync(1, 12.5m);
    }

    [Fact]
    public async Task ApproveAsync_pickup_address_field_delegates_to_jobCommandRepository_with_address()
    {
        await SeedJobAsync();
        var pairingId = await SeedPairingAsync();
        _sendToPartner.GetRateForJobAsync(pairingId, 1)
            .Returns(new PartnerRateForJobResponse { Source = "rate-card", RateCardRate = 200m });

        var address = new AddressViewModel { AddressLine1 = "42 Wallaby Way", AddressLine2 = "Sydney" };
        var payload = JsonSerializer.Serialize(address);

        var service = CreateService();
        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.PickupAddress),
            RequestedValue = payload
        }, CancellationToken.None);
        Assert.True(pending.Success);

        await MarkPeerOriginAsync(pending.Request!.Id);
        var approved = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);
        Assert.True(approved.Success, approved.Message);

        await _jobCommandRepository.Received(1).UpdatePickupAddressAsync(
            Arg.Is<UpdateAddressRequest>(r => r!.JobId == 1 && r.Address.AddressLine1 == "42 Wallaby Way"));
        await _jobCommandRepository.DidNotReceive().UpdateDeliveryAddressAsync(Arg.Any<UpdateAddressRequest>());
    }

    [Fact]
    public async Task ApproveAsync_delivery_address_field_routes_to_UpdateDeliveryAddressAsync()
    {
        await SeedJobAsync();
        var pairingId = await SeedPairingAsync();
        _sendToPartner.GetRateForJobAsync(pairingId, 1)
            .Returns(new PartnerRateForJobResponse { Source = "rate-card", RateCardRate = 200m });

        var payload = JsonSerializer.Serialize(new AddressViewModel { AddressLine1 = "1 Park Lane" });

        var service = CreateService();
        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.DeliveryAddress),
            RequestedValue = payload
        }, CancellationToken.None);

        await MarkPeerOriginAsync(pending.Request!.Id);
        var approved = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);
        Assert.True(approved.Success, approved.Message);

        await _jobCommandRepository.Received(1).UpdateDeliveryAddressAsync(
            Arg.Is<UpdateAddressRequest>(r => r!.JobId == 1 && r.Address.AddressLine1 == "1 Park Lane"));
        await _jobCommandRepository.DidNotReceive().UpdatePickupAddressAsync(Arg.Any<UpdateAddressRequest>());
    }

    [Fact]
    public async Task CreateLocalAsync_pickup_address_snapshots_current_address_as_camelCase_json()
    {
        await SeedJobAsync(pickupLine1: "10 Old Pickup St", pickupLine2: "Auckland CBD");
        await SeedPairingAsync();
        var newAddress = JsonSerializer.Serialize(new AddressViewModel { AddressLine1 = "99 New Pickup Rd" });

        var service = CreateService();
        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.PickupAddress),
            RequestedValue = newAddress
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(result.Request!.CurrentValue);

        // The history panel parses with camelCase keys (addressLine1..8), so the snapshot
        // must use Web defaults — otherwise the UI falls back to "—".
        using var doc = JsonDocument.Parse(result.Request!.CurrentValue!);
        Assert.Equal("10 Old Pickup St", doc.RootElement.GetProperty("addressLine1").GetString());
        Assert.Equal("Auckland CBD", doc.RootElement.GetProperty("addressLine2").GetString());
    }

    [Fact]
    public async Task CreateLocalAsync_delivery_address_snapshots_current_address()
    {
        await SeedJobAsync(deliveryLine1: "5 Old Drop Ln", deliveryLine2: "Wellington");
        await SeedPairingAsync();
        var newAddress = JsonSerializer.Serialize(new AddressViewModel { AddressLine1 = "12 New Drop Pl" });

        var service = CreateService();
        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.DeliveryAddress),
            RequestedValue = newAddress
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(result.Request!.CurrentValue);

        using var doc = JsonDocument.Parse(result.Request!.CurrentValue!);
        Assert.Equal("5 Old Drop Ln", doc.RootElement.GetProperty("addressLine1").GetString());
        Assert.Equal("Wellington", doc.RootElement.GetProperty("addressLine2").GetString());
    }

    [Fact]
    public async Task CreateLocalAsync_address_snapshot_is_null_when_all_lines_empty()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        var newAddress = JsonSerializer.Serialize(new AddressViewModel { AddressLine1 = "First time address" });

        var service = CreateService();
        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.PickupAddress),
            RequestedValue = newAddress
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Null(result.Request!.CurrentValue);
    }

    [Fact]
    public async Task ApproveAsync_applies_field_change()
    {
        await SeedJobAsync();
        var pairingId = await SeedPairingAsync();

        // Quantity carries RequiresCommercialRefresh=true; ApproveAsync now fetches the
        // rate-card first and aborts if it returns no rate. Stub a successful response so
        // the approval reaches the apply step.
        _sendToPartner.GetRateForJobAsync(pairingId, 1)
            .Returns(new PartnerRateForJobResponse { Source = "rate-card", RateCardRate = 150m });

        var service = CreateService();

        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "7"
        }, CancellationToken.None);
        Assert.True(pending.Success);

        await MarkPeerOriginAsync(pending.Request!.Id);
        var approved = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);

        Assert.True(approved.Success, approved.Message);
        Assert.Equal("Applied", approved.Request!.Status);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal((short)7, job.UcjbQty);

        await _partnerClient.Received(1).ForwardDecisionAsync(
            Arg.Any<int>(), pending.Request.SourceRequestUuid, "Approved",
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Requester_cannot_approve_or_reject_its_own_local_request()
    {
        await SeedJobAsync(initialQty: 3);
        await SeedPairingAsync();
        var service = CreateService();

        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "9"
        }, CancellationToken.None);
        var id = pending.Request!.Id;

        var approve = await service.ApproveAsync(id, new ApproveJobChangeRequestRequest { RequestId = id },
            CancellationToken.None);
        var reject = await service.RejectAsync(id, new RejectJobChangeRequestRequest { RequestId = id },
            CancellationToken.None);

        Assert.False(approve.Success);
        Assert.False(reject.Success);
        await using var ctx = CreateContext();
        Assert.Equal((short)3, ctx.TucJobs.Single(j => j.UcjbId == 1).UcjbQty);
        Assert.Equal("Pending", ctx.TucJobChangeRequests.Single(r => r.UjcrId == id).UjcrStatus);
        await _partnerClient.DidNotReceiveWithAnyArgs()
            .ForwardDecisionAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task RejectAsync_marks_rejected_and_does_not_change_job()
    {
        await SeedJobAsync(initialQty: 3);
        await SeedPairingAsync();
        var service = CreateService();

        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "9"
        }, CancellationToken.None);

        await MarkPeerOriginAsync(pending.Request!.Id);
        var rejected = await service.RejectAsync(pending.Request!.Id,
            new RejectJobChangeRequestRequest { RequestId = pending.Request.Id, Reason = "not authorised" },
            CancellationToken.None);

        Assert.True(rejected.Success);
        Assert.Equal("Rejected", rejected.Request!.Status);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal((short)3, job.UcjbQty);
    }

    // IM stamps OwnerTenantId = the local tenant on both sides; the receiver's copy is the one booked under the
    // pairing's connected-tenant client.
    private const int PairingClientId = 60;

    private async Task SeedLinkedJobAsync(bool inboundCopy)
    {
        var pairingId = await SeedPairingAsync(clientId: PairingClientId);
        await SeedJobAsync(partnerPairingId: pairingId, clientId: inboundCopy ? PairingClientId : 50);
    }

    [Fact]
    public async Task CreateLocalAsync_on_a_received_copy_is_raised_by_the_partner_for_the_owner_to_approve()
    {
        await SeedLinkedJobAsync(inboundCopy: true);

        var result = await CreateService().CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1, FieldName = nameof(JobChangeField.Quantity), RequestedValue = "5", Reason = "extra parcel"
        }, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("PartnerTenant", result.Request!.RequestingPartyType);
        Assert.Equal("OwnerTenant", result.Request.ApprovalPartyType);
    }

    [Theory]
    [InlineData(true, "OwnerTenant", "PartnerTenant")]
    [InlineData(false, "PartnerTenant", "OwnerTenant")]
    public async Task RecordPeerCreateAsync_takes_the_parties_from_which_side_the_job_is_on(
        bool inboundCopy, string requesting, string approving)
    {
        await SeedLinkedJobAsync(inboundCopy);

        var result = await CreateService().RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Speed),
            RequestedValue = "42",
            ApprovalMode = "Manual"
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(requesting, result.Request!.RequestingPartyType);
        Assert.Equal(approving, result.Request.ApprovalPartyType);
    }

    [Fact]
    public async Task Peer_calls_naming_nothing_here_are_NotFound_and_rule_refusals_are_not()
    {
        await SeedLinkedJobAsync(inboundCopy: false);
        var service = CreateService();

        var noMirror = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = Guid.NewGuid(), SourceRequestUuid = Guid.NewGuid(), FieldName = "Quantity", RequestedValue = "2"
        }, CancellationToken.None);
        var noRequestDecision = await service.RecordPeerDecisionAsync(Guid.NewGuid(),
            new PeerInboundChangeDecisionPayload { Outcome = "Approved" }, null, CancellationToken.None);
        var noRequestApplied = await service.RecordPeerAppliedAsync(Guid.NewGuid(),
            new PeerInboundChangeAppliedPayload(), null, CancellationToken.None);
        var unknownField = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value, SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Speed), RequestedValue = "42", ApprovalMode = "Manual"
        }, CancellationToken.None);
        var duplicate = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value, SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Speed), RequestedValue = "43", ApprovalMode = "Manual"
        }, CancellationToken.None);

        Assert.True(noMirror.NotFound);
        Assert.True(noRequestDecision.NotFound);
        Assert.True(noRequestApplied.NotFound);
        Assert.True(unknownField.Success);
        Assert.False(duplicate.Success);
        Assert.False(duplicate.NotFound);
    }

    [Fact]
    public async Task Recall_raised_by_the_sender_waits_for_the_partner_and_leaves_the_job_linked()
    {
        await SeedLinkedJobAsync(inboundCopy: false);
        _partnerClient.ForwardCreateAsync(default, default, default, default!, default, default, default, default!, default, default)
            .ReturnsForAnyArgs(new PartnerForwardResult { Success = true });

        var result = await CreateService().CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1, FieldName = nameof(JobChangeField.Recall), Reason = "customer cancelled"
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal("Pending", result.Request!.Status);
        Assert.Equal("PartnerTenant", result.Request.ApprovalPartyType);
        await _partnerClient.Received(1).ForwardCreateAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
            nameof(JobChangeField.Recall), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<string>(),
            Arg.Any<bool>(), Arg.Any<CancellationToken>());
        Assert.NotNull(await GetPartnerJobGuidAsync(1));
        await _links.DidNotReceiveWithAnyArgs().UnlinkAsync(default, default, default, default, default);
    }

    private async Task<JobChangeRequestResult> ReceiveRecallAsync(Guid sourceUuid) =>
        await CreateService().RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = sourceUuid,
            FieldName = nameof(JobChangeField.Recall),
            Reason = "customer cancelled",
            ApprovalMode = "Manual"
        }, CancellationToken.None);

    [Fact]
    public async Task Recall_received_before_pickup_voids_the_copy_and_tells_the_sender_it_applied()
    {
        var pairingId = await SeedPairingAsync(clientId: PairingClientId);
        await SeedJobAsync(partnerPairingId: pairingId, clientId: PairingClientId, status: (int)JobStatus.Accepted);
        var sourceUuid = Guid.NewGuid();

        var result = await ReceiveRecallAsync(sourceUuid);

        Assert.True(result.Success, result.Message);
        Assert.Equal("Applied", result.Request!.Status);
        await _jobCommandRepository.Received(1).VoidJobAsync(Arg.Is<VoidJobRequest>(r => r.JobId == 1 && r.VoidSingleJobOnly));
        await _linkedStopMiles.Received(1).RecalculateAfterVoidAsync(1);
        await _partnerClient.Received(1).ForwardAppliedAsync(pairingId, sourceUuid, null, Arg.Any<CancellationToken>());
        await using var ctx = CreateContext();
        Assert.True(ctx.TucJobs.Single(j => j.UcjbId == 1).UcjbVoid);
    }

    [Fact]
    public async Task Recall_received_after_pickup_is_recorded_as_rejected_and_the_sender_is_told_why()
    {
        var pairingId = await SeedPairingAsync(clientId: PairingClientId);
        await SeedJobAsync(partnerPairingId: pairingId, clientId: PairingClientId, status: (int)JobStatus.PickedUp);
        var sourceUuid = Guid.NewGuid();

        var result = await ReceiveRecallAsync(sourceUuid);

        Assert.True(result.Success, result.Message);
        Assert.Equal("Rejected", result.Request!.Status);
        await _jobCommandRepository.DidNotReceiveWithAnyArgs().VoidJobAsync(default!);
        await _partnerClient.Received(1).ForwardDecisionAsync(pairingId, sourceUuid, "Rejected",
            Arg.Is<string?>(r => r!.Contains("picked up")), Arg.Any<CancellationToken>());
        await using var ctx = CreateContext();
        Assert.False(ctx.TucJobs.Single(j => j.UcjbId == 1).UcjbVoid);
    }

    [Fact]
    public async Task Recall_of_a_copy_already_voided_counts_as_applied()
    {
        var pairingId = await SeedPairingAsync(clientId: PairingClientId);
        await SeedJobAsync(partnerPairingId: pairingId, clientId: PairingClientId, status: (int)JobStatus.Void);
        await using (var ctx = CreateContext())
        {
            await ctx.TucJobs.Where(j => j.UcjbId == 1).ExecuteUpdateAsync(s => s.SetProperty(j => j.UcjbVoid, true),
                TestContext.Current.CancellationToken);
        }

        var result = await ReceiveRecallAsync(Guid.NewGuid());

        Assert.Equal("Applied", result.Request!.Status);
        await _jobCommandRepository.Received(1).VoidJobAsync(Arg.Is<VoidJobRequest>(r => r.JobId == 1));
    }

    [Fact]
    public async Task Recall_of_a_delivered_copy_says_it_was_delivered()
    {
        var pairingId = await SeedPairingAsync(clientId: PairingClientId);
        await SeedJobAsync(partnerPairingId: pairingId, clientId: PairingClientId, status: (int)JobStatus.Completed);

        var result = await ReceiveRecallAsync(Guid.NewGuid());

        Assert.Equal("Rejected", result.Request!.Status);
        await _partnerClient.Received(1).ForwardDecisionAsync(pairingId, Arg.Any<Guid>(), "Rejected",
            Arg.Is<string?>(r => r!.Contains("delivered")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_replayed_source_uuid_from_another_pairing_reveals_nothing()
    {
        var jobPairing = await SeedPairingAsync("200");
        var otherPairing = await SeedPairingAsync("300");
        await SeedJobAsync(partnerPairingId: jobPairing, clientId: 50);
        var service = CreateService();
        var payload = new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value, SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Speed), RequestedValue = "42", PairingId = jobPairing
        };
        Assert.True((await service.RecordPeerCreateAsync(payload, CancellationToken.None)).Success);

        payload.PairingId = otherPairing;
        var replay = await service.RecordPeerCreateAsync(payload, CancellationToken.None);

        Assert.False(replay.Success);
        Assert.Null(replay.Request);
    }

    [Fact]
    public async Task Recall_outcome_that_cannot_reach_the_sender_fails_the_call_and_a_replay_sends_it_again()
    {
        var pairingId = await SeedPairingAsync(clientId: PairingClientId);
        await SeedJobAsync(partnerPairingId: pairingId, clientId: PairingClientId, status: (int)JobStatus.Accepted);
        var sourceUuid = Guid.NewGuid();
        _partnerClient.ForwardAppliedAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<decimal?>(), Arg.Any<CancellationToken>())
            .Returns(new PartnerForwardResult { Success = false, Message = "IM down" }, new PartnerForwardResult { Success = true });

        await Assert.ThrowsAnyAsync<Exception>(() => ReceiveRecallAsync(sourceUuid));
        var replay = await ReceiveRecallAsync(sourceUuid);

        Assert.True(replay.Success, replay.Message);
        Assert.Equal("Applied", replay.Request!.Status);
        await _partnerClient.Received(2).ForwardAppliedAsync(pairingId, sourceUuid, null, Arg.Any<CancellationToken>());
        await _jobCommandRepository.Received(1).VoidJobAsync(Arg.Any<VoidJobRequest>());
    }

    [Fact]
    public async Task Recall_whose_void_clean_up_fails_stays_pending_and_a_replay_finishes_the_void()
    {
        var pairingId = await SeedPairingAsync(clientId: PairingClientId);
        await SeedJobAsync(partnerPairingId: pairingId, clientId: PairingClientId, status: (int)JobStatus.Accepted);
        var sourceUuid = Guid.NewGuid();
        _jobCommandRepository.VoidJobAsync(Arg.Any<VoidJobRequest>())
            .Returns(_ => throw new TimeoutException("deadlock"), _ => Task.CompletedTask);

        await Assert.ThrowsAsync<TimeoutException>(() => ReceiveRecallAsync(sourceUuid));
        await using (var ctx = CreateContext())
        {
            Assert.Equal(JobChangeRequestStatus.Pending, ctx.TucJobChangeRequests.Single(r => r.UjcrSourceRequestUuid == sourceUuid).UjcrStatus);
        }

        var replay = await ReceiveRecallAsync(sourceUuid);

        Assert.Equal("Applied", replay.Request!.Status);
        await _jobCommandRepository.Received(2).VoidJobAsync(Arg.Is<VoidJobRequest>(r => r.JobId == 1));
        await _partnerClient.Received(1).ForwardAppliedAsync(pairingId, sourceUuid, null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Recall_from_the_partner_side_is_refused()
    {
        await SeedLinkedJobAsync(inboundCopy: false);

        var result = await ReceiveRecallAsync(Guid.NewGuid());

        Assert.False(result.Success);
        Assert.False(result.NotFound);
        Assert.Contains("RECALL_OWNER_ONLY", result.Message);
        await _jobCommandRepository.DidNotReceiveWithAnyArgs().VoidJobAsync(default!);
    }

    [Fact]
    public async Task Recall_applied_by_the_partner_unlinks_the_senders_job()
    {
        await SeedLinkedJobAsync(inboundCopy: false);
        var guid = (await GetPartnerJobGuidAsync(1))!.Value;
        var sourceUuid = Guid.NewGuid();
        await using (var ctx = CreateContext())
        {
            ctx.TucJobChangeRequests.Add(new TucJobChangeRequest
            {
                UjcrJobId = 1, UjcrSourceRequestUuid = sourceUuid, UjcrOrigin = "Local", UjcrFieldName = nameof(JobChangeField.Recall),
                UjcrRequestingPartyType = "OwnerTenant", UjcrApprovalPartyType = "PartnerTenant",
                UjcrStatus = JobChangeRequestStatus.Pending, UjcrApprovalMode = "Manual", UjcrRequestedAtUtc = DateTime.UtcNow
            });
            await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var result = await CreateService().RecordPeerAppliedAsync(sourceUuid, new PeerInboundChangeAppliedPayload(), null, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal("Applied", result.Request!.Status);
        await _links.Received(1).UnlinkAsync(guid, PartnerUnlinkReason.RecallApplied, Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Recall_applied_after_the_sender_cancelled_still_unlinks_the_senders_job()
    {
        await SeedLinkedJobAsync(inboundCopy: false);
        var guid = (await GetPartnerJobGuidAsync(1))!.Value;
        var sourceUuid = Guid.NewGuid();
        await using (var ctx = CreateContext())
        {
            ctx.TucJobChangeRequests.Add(new TucJobChangeRequest
            {
                UjcrJobId = 1, UjcrSourceRequestUuid = sourceUuid, UjcrOrigin = "Local", UjcrFieldName = nameof(JobChangeField.Recall),
                UjcrRequestingPartyType = "OwnerTenant", UjcrApprovalPartyType = "PartnerTenant",
                UjcrStatus = JobChangeRequestStatus.Cancelled, UjcrApprovalMode = "Manual", UjcrRequestedAtUtc = DateTime.UtcNow
            });
            await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var result = await CreateService().RecordPeerAppliedAsync(sourceUuid, new PeerInboundChangeAppliedPayload(), null, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal("Cancelled", result.Request!.Status);
        await _links.Received(1).UnlinkAsync(guid, PartnerUnlinkReason.RecallApplied, Arg.Any<string?>(), Arg.Any<int?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_peer_call_from_another_pairing_never_touches_this_pairings_job_or_requests()
    {
        var jobPairing = await SeedPairingAsync("200");
        var otherPairing = await SeedPairingAsync("300");
        await SeedJobAsync(partnerPairingId: jobPairing, clientId: 50);
        var sourceUuid = Guid.NewGuid();
        await using (var ctx = CreateContext())
        {
            ctx.TucJobChangeRequests.Add(new TucJobChangeRequest
            {
                UjcrJobId = 1, UjcrPairingId = jobPairing, UjcrSourceRequestUuid = sourceUuid, UjcrOrigin = "Local",
                UjcrFieldName = nameof(JobChangeField.Quantity), UjcrRequestedValue = "9", UjcrRequestingPartyType = "OwnerTenant",
                UjcrApprovalPartyType = "PartnerTenant", UjcrStatus = JobChangeRequestStatus.Pending, UjcrApprovalMode = "Manual",
                UjcrRequestedAtUtc = DateTime.UtcNow
            });
            await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var service = CreateService();
        var create = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value, SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Speed), RequestedValue = "42", PairingId = otherPairing
        }, CancellationToken.None);
        var decision = await service.RecordPeerDecisionAsync(sourceUuid, new PeerInboundChangeDecisionPayload { Outcome = "Approved" },
            otherPairing, CancellationToken.None);
        var applied = await service.RecordPeerAppliedAsync(sourceUuid, new PeerInboundChangeAppliedPayload(), otherPairing,
            CancellationToken.None);

        Assert.True(create.NotFound);
        Assert.True(decision.NotFound);
        Assert.True(applied.NotFound);
        await using var check = CreateContext();
        Assert.Equal((short)3, check.TucJobs.Single(j => j.UcjbId == 1).UcjbQty);
        Assert.Equal(JobChangeRequestStatus.Pending, check.TucJobChangeRequests.Single(r => r.UjcrSourceRequestUuid == sourceUuid).UjcrStatus);
    }

    [Fact]
    public async Task RecordPeerCreateAsync_is_idempotent_on_source_uuid()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        var service = CreateService();
        var sourceUuid = Guid.NewGuid();
        var payload = new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = sourceUuid,
            FieldName = nameof(JobChangeField.Speed),
            RequestedValue = "42",
            ApprovalMode = "Manual"
        };

        var first = await service.RecordPeerCreateAsync(payload, CancellationToken.None);
        var second = await service.RecordPeerCreateAsync(payload, CancellationToken.None);

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.Equal(first.Request!.Id, second.Request!.Id);

        await using var ctx = CreateContext();
        Assert.Single(ctx.TucJobChangeRequests.Where(r => r.UjcrSourceRequestUuid == sourceUuid));
    }

    [Fact]
    public async Task RecordPeerAppliedAsync_writes_new_commercial_amount_to_tucJob()
    {
        await SeedJobAsync(initialAgreedRate: 100m);
        await SeedPairingAsync();
        var service = CreateService();
        var sourceUuid = Guid.NewGuid();
        var payload = new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = sourceUuid,
            FieldName = nameof(JobChangeField.PartnerAgreedRate),
            RequestedValue = "150.00",
            ApprovalMode = "Manual",
            RequiresCommercialRefresh = true
        };
        await service.RecordPeerCreateAsync(payload, CancellationToken.None);

        var before = DateTime.UtcNow;
        var applied = await service.RecordPeerAppliedAsync(sourceUuid,
            new PeerInboundChangeAppliedPayload { NewCommercialAmount = 150m }, null, CancellationToken.None);
        var after = DateTime.UtcNow;

        Assert.True(applied.Success);
        Assert.Equal("Applied", applied.Request!.Status);
        Assert.NotNull(applied.Request.AppliedAt);
        Assert.InRange(applied.Request.AppliedAt!.Value, before.AddSeconds(-1), after.AddSeconds(1));

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal(150m, job.PartnerAgreedRate);

        var row = ctx.TucJobChangeRequests.Single(r => r.UjcrSourceRequestUuid == sourceUuid);
        Assert.NotNull(row.UjcrAppliedAtUtc);
        Assert.Null(row.UjcrRespondedAtUtc);
    }

    [Fact]
    public async Task CreateLocalAsync_errors_when_multiple_active_pairings_and_no_pairingId_provided()
    {
        await SeedJobAsync();
        await SeedPairingAsync(partnerTenantId: "200");
        await SeedPairingAsync(partnerTenantId: "300");
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5"
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Multiple active partner pairings", result.Message);
    }

    [Fact]
    public async Task CreateLocalAsync_uses_explicit_pairingId_when_provided()
    {
        await SeedJobAsync();
        var firstId = await SeedPairingAsync(partnerTenantId: "200");
        var secondId = await SeedPairingAsync(partnerTenantId: "300");
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            PairingId = secondId
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(secondId, result.Request!.PairingId);
        Assert.NotEqual(firstId, result.Request.PairingId);
    }

    [Fact]
    public async Task CreateLocalAsync_rejects_inactive_explicit_pairing()
    {
        await SeedJobAsync();
        var revokedId = await SeedPairingAsync(status: "Revoked");
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            PairingId = revokedId
        }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("not active", result.Message);
    }

    // Multi-active-pairings disambiguator. Both outbound and inbound partner jobs
    // carry the source pairing on TucJob.PartnerPairingId (stamped at SendToPartner
    // time / IM ingestion respectively). The resolver reads it directly — no link
    // table involved.
    [Fact]
    public async Task CreateLocalAsync_uses_pairing_from_TucJob_PartnerPairingId_when_multiple_actives()
    {
        var firstId = await SeedPairingAsync(partnerTenantId: "200");
        var secondId = await SeedPairingAsync(partnerTenantId: "300");
        await SeedJobAsync(partnerPairingId: secondId);
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5"
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(secondId, result.Request!.PairingId);
        Assert.NotEqual(firstId, result.Request.PairingId);
    }

    [Fact]
    public async Task CreateLocalAsync_explicit_pairingId_wins_over_TucJob_PartnerPairingId()
    {
        var firstId = await SeedPairingAsync(partnerTenantId: "200");
        var secondId = await SeedPairingAsync(partnerTenantId: "300");
        await SeedJobAsync(partnerPairingId: firstId);
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            PairingId = secondId
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(secondId, result.Request!.PairingId);
    }

    [Fact]
    public async Task ApproveAsync_records_old_rate_from_before_update_for_rate_changes()
    {
        // Pre-fix: oldRate was captured AFTER ApplyFieldChangeAsync overwrote the column,
        // so old/new always ended up identical. This test would fail under the old code.
        await SeedJobAsync(initialAgreedRate: 100m);
        await SeedPairingAsync();
        var service = CreateService();

        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.PartnerAgreedRate),
            RequestedValue = "175.50"
        }, CancellationToken.None);
        Assert.True(pending.Success, pending.Message);

        await MarkPeerOriginAsync(pending.Request!.Id);
        var approved = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);

        Assert.True(approved.Success, approved.Message);
        Assert.Equal(100m, approved.Request!.OldCommercialAmount);
        Assert.Equal(175.50m, approved.Request.NewCommercialAmount);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal(175.50m, job.PartnerAgreedRate);
    }

    [Fact]
    public async Task RecordPeerCreateAsync_stores_canonical_field_name_so_approve_applies_it()
    {
        await SeedJobAsync(initialQty: 3);
        await SeedPairingAsync();
        _sendToPartner.GetRateForJobAsync(Arg.Any<int>(), 1)
            .Returns(new PartnerRateForJobResponse { Source = "rate-card", RateCardRate = 120m });
        var service = CreateService();

        var created = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = Guid.NewGuid(),
            FieldName = "quantity",
            RequestedValue = "9",
            ApprovalMode = "Manual",
            RequiresCommercialRefresh = true
        }, CancellationToken.None);
        Assert.True(created.Success, created.Message);
        Assert.Equal(nameof(JobChangeField.Quantity), created.Request!.FieldName);

        var approved = await service.ApproveAsync(created.Request.Id,
            new ApproveJobChangeRequestRequest { RequestId = created.Request.Id }, CancellationToken.None);

        Assert.True(approved.Success, approved.Message);
        await using var ctx = CreateContext();
        Assert.Equal((short)9, ctx.TucJobs.Single(j => j.UcjbId == 1).UcjbQty);
    }

    [Fact]
    public async Task RecordPeerAppliedAsync_captures_old_rate_before_overwriting_job_column()
    {
        await SeedJobAsync(initialAgreedRate: 100m);
        await SeedPairingAsync();
        var service = CreateService();
        var sourceUuid = Guid.NewGuid();
        await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = sourceUuid,
            FieldName = nameof(JobChangeField.PartnerAgreedRate),
            RequestedValue = "150.00",
            ApprovalMode = "Manual",
            RequiresCommercialRefresh = true
        }, CancellationToken.None);

        var applied = await service.RecordPeerAppliedAsync(sourceUuid,
            new PeerInboundChangeAppliedPayload { NewCommercialAmount = 150m }, null, CancellationToken.None);

        Assert.True(applied.Success);
        Assert.Equal(100m, applied.Request!.OldCommercialAmount);
        Assert.Equal(150m, applied.Request.NewCommercialAmount);
    }

    [Fact]
    public async Task ApproveAsync_returns_failure_when_row_was_modified_concurrently()
    {
        // Old code: did the rowversion compare in C# against the just-loaded row, so a
        // concurrent writer between FirstOrDefaultAsync and SaveChangesAsync would be
        // silently overwritten. Now EF carries the supplied rowversion as OriginalValues
        // and the DB enforces the check at UPDATE time.
        await SeedJobAsync();
        var pairingId = await SeedPairingAsync();
        // Approval now fetches the rate-card BEFORE the concurrency check; without a stub
        // it would bail out with "Could not re-rate" and never reach the rowversion path.
        _sendToPartner.GetRateForJobAsync(pairingId, 1)
            .Returns(new PartnerRateForJobResponse { Source = "rate-card", RateCardRate = 150m });

        var service = CreateService();

        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5"
        }, CancellationToken.None);
        Assert.True(pending.Success);

        var staleRowVersion = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };

        await MarkPeerOriginAsync(pending.Request!.Id);
        var approved = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id, RowVersion = staleRowVersion },
            CancellationToken.None);

        Assert.False(approved.Success);
        Assert.Contains("modified", approved.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListForJobAsync_caps_result_count()
    {
        // Hand-write 150 rows and confirm only the 100 most recent come back. Prevents
        // pathological jobs from returning thousands of historical requests to the UI.
        await SeedJobAsync();
        await SeedPairingAsync();
        await using (var ctx = CreateContext())
        {
            for (var i = 0; i < 150; i++)
                ctx.TucJobChangeRequests.Add(new TucJobChangeRequest
                {
                    UjcrJobId = 1,
                    UjcrSourceRequestUuid = Guid.NewGuid(),
                    UjcrOrigin = "Local",
                    UjcrRequestingPartyType = "OwnerTenant",
                    UjcrApprovalPartyType = "PartnerTenant",
                    UjcrFieldName = $"Notes-{i}",
                    UjcrStatus = "Applied",
                    UjcrApprovalMode = "Auto",
                    UjcrRequestedAtUtc = DateTime.UtcNow.AddMinutes(-i)
                });
            await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var service = CreateService();
        var rows = await service.ListForJobAsync(1, CancellationToken.None);

        Assert.Equal(100, rows.Count);
    }

    [Theory]
    [InlineData(nameof(JobChangeField.ProgressNote), "Progress")]
    [InlineData(nameof(JobChangeField.PodNote), "POD")]
    public async Task CreateLocalAsync_progress_and_pod_notes_append_to_existing_notes(string fieldName, string label)
    {
        await SeedJobAsync(); // existing notes "original notes"
        await SeedPairingAsync();
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = fieldName,
            RequestedValue = "at reception"
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal("Applied", result.Request!.Status);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal($"original notes\n[{label}] at reception", job.UcjbNotes);
    }

    [Fact]
    public async Task CreateLocalAsync_progress_note_writes_to_empty_notes_without_leading_newline()
    {
        await SeedJobAsync(initialNotes: null);
        await SeedPairingAsync();
        var service = CreateService();

        var result = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.ProgressNote),
            RequestedValue = "first note"
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal("[Progress] first note", job.UcjbNotes);
    }

    [Fact]
    public async Task ApproveAsync_rejects_row_whose_field_name_is_not_a_known_enum_value()
    {
        // Peer-create writes payload.FieldName verbatim. If the originator ships a
        // newer field-set than this version knows, the local approve must refuse
        // rather than silently mark the row Applied without touching the job.
        await SeedJobAsync();
        await SeedPairingAsync();
        var pairing = await GetSinglePairingIdAsync();

        await using (var ctx = CreateContext())
        {
            ctx.TucJobChangeRequests.Add(new TucJobChangeRequest
            {
                UjcrJobId = 1,
                UjcrPairingId = pairing,
                UjcrSourceRequestUuid = Guid.NewGuid(),
                UjcrOrigin = "Peer",
                UjcrRequestingPartyType = "PartnerTenant",
                UjcrApprovalPartyType = "OwnerTenant",
                UjcrFieldName = "ServiceWindow", // not in the JobChangeField enum
                UjcrRequestedValue = "12 Newland Rd",
                UjcrStatus = "Pending",
                UjcrApprovalMode = "Manual",
                UjcrRequestedAtUtc = DateTime.UtcNow
            });
            await ctx.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        int rowId;
        await using (var ctx = CreateContext())
            rowId = ctx.TucJobChangeRequests.Single().UjcrId;

        var service = CreateService();
        var result = await service.ApproveAsync(rowId,
            new ApproveJobChangeRequestRequest { RequestId = rowId }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("not supported", result.Message);

        await using var verify = CreateContext();
        Assert.Equal("Pending", verify.TucJobChangeRequests.Single(r => r.UjcrId == rowId).UjcrStatus);
    }

    [Fact]
    public async Task ApproveAsync_refreshes_commercial_amount_via_rate_for_job_for_non_rate_field()
    {
        // Quantity is flagged RequiresCommercialRefresh=true by the policy. On approval
        // the service should re-rate the job through ISendToPartnerService and write the
        // refreshed amount to both tucJob.PartnerAgreedRate and the request row.
        await SeedJobAsync(initialAgreedRate: 100m);
        var pairingId = await SeedPairingAsync();
        _sendToPartner
            .GetRateForJobAsync(pairingId, 1)
            .Returns(new PartnerRateForJobResponse { RateCardRate = 137.50m, Source = "rate-card" });

        var service = CreateService();
        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "9"
        }, CancellationToken.None);
        Assert.True(pending.Success);

        await MarkPeerOriginAsync(pending.Request!.Id);
        var approved = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);

        Assert.True(approved.Success, approved.Message);
        Assert.Equal(100m, approved.Request!.OldCommercialAmount);
        Assert.Equal(137.50m, approved.Request.NewCommercialAmount);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal(137.50m, job.PartnerAgreedRate);
        Assert.Equal((short)9, job.UcjbQty);

        // Refreshed amount must travel to the peer so the mirror job stays consistent.
        await _partnerClient.Received(1).ForwardAppliedAsync(
            pairingId, pending.Request.SourceRequestUuid, 137.50m, Arg.Any<CancellationToken>());
    }

    // Supplanted by ApproveAsync_blocks_when_commercial_refresh_returns_no_rate: the
    // service no longer silently skips refresh failures, it fails the approval with a
    // clear message so the user can retry. See that test for the new contract.

    [Fact]
    public async Task ApproveAsync_does_not_call_rate_for_job_when_field_is_partner_agreed_rate()
    {
        // Rate changes carry their own amount in the request — re-rating against the
        // rate card would override what the dispatcher and counterparty already agreed.
        await SeedJobAsync(initialAgreedRate: 100m);
        await SeedPairingAsync();
        var service = CreateService();
        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.PartnerAgreedRate),
            RequestedValue = "200"
        }, CancellationToken.None);

        await MarkPeerOriginAsync(pending.Request!.Id);
        await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);

        await _sendToPartner.DidNotReceive().GetRateForJobAsync(Arg.Any<int>(), Arg.Any<int>());

        await using var ctx = CreateContext();
        Assert.Equal(200m, ctx.TucJobs.Single(j => j.UcjbId == 1).PartnerAgreedRate);
    }

    [Fact]
    public async Task RecordPeerAppliedAsync_applies_field_change_and_writes_amount_for_quantity_change()
    {
        // Originator-side: peer signals "applied" for a Quantity change with a refreshed
        // commercial amount. Both the field and the price must land on the local job.
        await SeedJobAsync(initialQty: 3, initialAgreedRate: 100m);
        await SeedPairingAsync();
        var service = CreateService();
        var sourceUuid = Guid.NewGuid();
        await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = sourceUuid,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "9",
            ApprovalMode = "Manual",
            RequiresCommercialRefresh = true
        }, CancellationToken.None);

        var applied = await service.RecordPeerAppliedAsync(sourceUuid,
            new PeerInboundChangeAppliedPayload { NewCommercialAmount = 137.50m }, null, CancellationToken.None);

        Assert.True(applied.Success, applied.Message);
        Assert.Equal("Applied", applied.Request!.Status);
        Assert.Equal(100m, applied.Request.OldCommercialAmount);
        Assert.Equal(137.50m, applied.Request.NewCommercialAmount);

        await using var ctx = CreateContext();
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal((short)9, job.UcjbQty);
        Assert.Equal(137.50m, job.PartnerAgreedRate);
    }

    [Fact]
    public async Task CancelAsync_marks_row_cancelled_and_notifies_peer()
    {
        await SeedJobAsync();
        var pairingId = await SeedPairingAsync();
        var service = CreateService();

        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "9"
        }, CancellationToken.None);

        var cancelled = await service.CancelAsync(pending.Request!.Id,
            new CancelJobChangeRequestRequest { RequestId = pending.Request.Id, Reason = "no longer needed" },
            CancellationToken.None);

        Assert.True(cancelled.Success, cancelled.Message);
        Assert.Equal("Cancelled", cancelled.Request!.Status);

        await _partnerClient.Received(1).ForwardDecisionAsync(
            pairingId, pending.Request.SourceRequestUuid, "Cancelled",
            Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CancelAsync_refuses_to_cancel_a_peer_originated_row()
    {
        // Only the originator can retract. A row with Origin=Peer must be rejected via
        // RejectAsync, never cancelled — Cancelled means "the requester took it back."
        await SeedJobAsync();
        await SeedPairingAsync();
        var service = CreateService();

        var peer = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            ApprovalMode = "Manual"
        }, CancellationToken.None);

        var attempted = await service.CancelAsync(peer.Request!.Id,
            new CancelJobChangeRequestRequest { RequestId = peer.Request.Id }, CancellationToken.None);

        Assert.False(attempted.Success);
        Assert.Contains("originator", attempted.Message);
    }

    [Fact]
    public async Task RecordPeerDecisionAsync_handles_cancelled_outcome_from_peer()
    {
        // The peer-side row gets marked Cancelled when the originator retracts upstream.
        await SeedJobAsync();
        await SeedPairingAsync();
        var service = CreateService();

        var sourceUuid = Guid.NewGuid();
        await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = sourceUuid,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            ApprovalMode = "Manual"
        }, CancellationToken.None);

        var result = await service.RecordPeerDecisionAsync(sourceUuid,
            new PeerInboundChangeDecisionPayload { Outcome = "Cancelled" }, null, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("Cancelled", result.Request!.Status);
    }

    [Fact]
    public async Task RecordPeerAppliedAsync_short_circuits_if_row_is_cancelled()
    {
        // Late Applied event after originator cancelled: must not silently re-mutate
        // the local tucJob. Idempotent return, no field change.
        await SeedJobAsync(initialQty: 3);
        await SeedPairingAsync();
        var service = CreateService();

        // Local-originated, cancelled.
        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "9"
        }, CancellationToken.None);
        await service.CancelAsync(pending.Request!.Id,
            new CancelJobChangeRequestRequest { RequestId = pending.Request.Id }, CancellationToken.None);

        // Late peer-applied arrives — must short-circuit.
        var applied = await service.RecordPeerAppliedAsync(pending.Request.SourceRequestUuid,
            new PeerInboundChangeAppliedPayload { NewCommercialAmount = 137.50m }, null, CancellationToken.None);

        Assert.True(applied.Success);
        Assert.Equal("Cancelled", applied.Request!.Status);

        await using var ctx = CreateContext();
        Assert.Equal((short)3, ctx.TucJobs.Single(j => j.UcjbId == 1).UcjbQty);
    }

    [Fact]
    public async Task RecordPeerCreateAsync_resolves_pairing_by_partner_tenant_id()
    {
        // Multi-active pairings + PartnerTenantId hint → unique match. Without the hint
        // the same setup would error with "Multiple active partner pairings exist".
        await SeedJobAsync();
        var firstId = await SeedPairingAsync(partnerTenantId: "200");
        var secondId = await SeedPairingAsync(partnerTenantId: "300");
        var service = CreateService();

        var result = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value,
            SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            ApprovalMode = "Manual",
            PartnerTenantId = "300"
        }, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(secondId, result.Request!.PairingId);
        Assert.NotEqual(firstId, result.Request.PairingId);
    }

    private async Task<int> GetSinglePairingIdAsync()
    {
        await using var ctx = CreateContext();
        return ctx.IntMgrPartnerPairings.Single().Id;
    }

    [Fact]
    public async Task HasActivePartnersAsync_returns_false_when_no_pairings_exist()
    {
        var service = CreateService();

        var result = await service.HasActivePartnersAsync(CancellationToken.None);

        Assert.False(result);
    }

    [Fact]
    public async Task HasActivePartnersAsync_returns_true_when_an_active_pairing_exists()
    {
        await SeedPairingAsync(status: "Active");
        var service = CreateService();

        var result = await service.HasActivePartnersAsync(CancellationToken.None);

        Assert.True(result);
    }

    [Fact]
    public async Task HasActivePartnersAsync_ignores_non_active_pairings()
    {
        await SeedPairingAsync(partnerTenantId: "201", status: "Revoked");
        await SeedPairingAsync(partnerTenantId: "202", status: "Pending");
        var service = CreateService();

        var result = await service.HasActivePartnersAsync(CancellationToken.None);

        Assert.False(result);
    }

    [Fact]
    public async Task ApproveAsync_blocks_when_commercial_refresh_returns_no_rate()
    {
        // GIVEN a pending Manual change that requires commercial refresh
        await SeedJobAsync(initialQty: 3, initialAgreedRate: 100m);
        var pairingId = await SeedPairingAsync();
        var service = CreateService();

        var pending = await service.CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1,
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5"
        }, CancellationToken.None);
        Assert.True(pending.Success);

        // AND the rate-card lookup returns "no rate"
        _sendToPartner.GetRateForJobAsync(pairingId, 1)
            .Returns(new PartnerRateForJobResponse { Source = "none" });

        // WHEN we try to approve
        await MarkPeerOriginAsync(pending.Request!.Id);
        var result = await service.ApproveAsync(pending.Request!.Id,
            new ApproveJobChangeRequestRequest { RequestId = pending.Request.Id },
            CancellationToken.None);

        // THEN approval fails AND the job stays unchanged AND the row stays Pending
        Assert.False(result.Success);
        Assert.Contains("re-rate", result.Message, StringComparison.OrdinalIgnoreCase);

        await using var ctx = CreateContext();
        var row = ctx.TucJobChangeRequests.Single(r => r.UjcrId == pending.Request.Id);
        Assert.Equal(JobChangeRequestStatus.Pending, row.UjcrStatus);
        var job = ctx.TucJobs.Single(j => j.UcjbId == 1);
        Assert.Equal((short)3, job.UcjbQty); // Quantity not applied
        Assert.Equal(100m, job.PartnerAgreedRate);
    }

    [Fact]
    public async Task RecordPeerCreateAsync_rejects_duplicate_pending_for_same_field()
    {
        await SeedJobAsync();
        var partnerJobGuid = (await GetPartnerJobGuidAsync(1))!.Value;
        await SeedPairingAsync();
        var service = CreateService();

        // First peer-inbound: lands cleanly.
        var first = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = partnerJobGuid,
            SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "5",
            ApprovalMode = "Manual"
        }, CancellationToken.None);
        Assert.True(first.Success);

        // Second peer-inbound for the same field with a different SourceRequestUuid:
        // should be refused, NOT silently queued alongside the first.
        var second = await service.RecordPeerCreateAsync(new PeerInboundChangeRequestPayload
        {
            PartnerJobGuid = partnerJobGuid,
            SourceRequestUuid = Guid.NewGuid(),
            FieldName = nameof(JobChangeField.Quantity),
            RequestedValue = "9",
            ApprovalMode = "Manual"
        }, CancellationToken.None);

        Assert.False(second.Success);
        Assert.Contains("already exists", second.Message);
    }

    private static AgentInboundChangeRequestPayload AgentPayload(
        string callId = "call-1", int jobId = 1, params (string Field, string? Value)[] changes) =>
        new()
        {
            JobId = jobId,
            CallId = callId,
            Reason = "Caller asked for a later pickup",
            Changes = changes
                .Select(c => new AgentInboundFieldChange
                {
                    SourceRequestUuid = Guid.NewGuid(), FieldName = c.Field, RequestedValue = c.Value
                })
                .ToList()
        };

    [Fact]
    public async Task RecordAgentCreateAsync_creates_one_pending_voice_agent_row_per_field_without_peer_forwarding()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);
        var service = CreateService();

        var result = await service.RecordAgentCreateAsync(
            AgentPayload("call-9", 1, (nameof(JobChangeField.RefA), "PO-77"), (nameof(JobChangeField.DeliverBy), "2026-10-08T15:00:00")),
            CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, result.Requests.Count);
        await using var ctx = CreateContext();
        var rows = await ctx.TucJobChangeRequests.OrderBy(r => r.UjcrId).ToListAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r =>
        {
            Assert.Equal("VoiceAgent", r.UjcrOrigin);
            Assert.Equal(JobChangeRequestStatus.Pending, r.UjcrStatus);
            Assert.Null(r.UjcrPairingId);
            Assert.Equal("OwnerTenant", r.UjcrApprovalPartyType);
            Assert.Contains("call-9", r.UjcrReason);
        });
        Assert.Equal("PO-77", rows.Single(r => r.UjcrFieldName == nameof(JobChangeField.RefA)).UjcrRequestedValue);
        await _partnerClient.DidNotReceiveWithAnyArgs().ForwardCreateAsync(0, Guid.Empty, Guid.Empty, null!, null,
            null, null, null!, false, CancellationToken.None);
    }

    [Fact]
    public async Task RecordAgentCreateAsync_stays_pending_even_for_fields_the_policy_would_auto_apply()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);
        var service = CreateService();

        await service.RecordAgentCreateAsync(AgentPayload("call-1", 1, (nameof(JobChangeField.RefA), "PO-1")),
            CancellationToken.None);

        await using var ctx = CreateContext();
        var row = await ctx.TucJobChangeRequests.SingleAsync(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(JobChangeRequestStatus.Pending, row.UjcrStatus);
        Assert.Null(await ctx.TucJobs.Where(j => j.UcjbId == 1).Select(j => j.UcjbClientRefa).SingleAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordAgentCreateAsync_is_idempotent_on_source_uuid()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);
        var service = CreateService();
        var payload = AgentPayload("call-1", 1, (nameof(JobChangeField.RefA), "PO-1"));

        var first = await service.RecordAgentCreateAsync(payload, CancellationToken.None);
        var second = await service.RecordAgentCreateAsync(payload, CancellationToken.None);

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.Equal(first.Requests.Single().Id, second.Requests.Single().Id);
        await using var ctx = CreateContext();
        Assert.Equal(1, await ctx.TucJobChangeRequests.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordAgentCreateAsync_fails_when_job_not_found()
    {
        var result = await CreateService().RecordAgentCreateAsync(
            AgentPayload("call-1", 999_999, (nameof(JobChangeField.RefA), "x")), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("not found", result.Message);
    }

    [Theory]
    [InlineData(nameof(JobChangeField.Notes), "x")]
    [InlineData(nameof(JobChangeField.PartnerAgreedRate), "10")]
    [InlineData(nameof(JobChangeField.PickupAddress), "{}")]
    [InlineData("NotAField", "x")]
    public async Task RecordAgentCreateAsync_refuses_fields_outside_the_agent_set_and_writes_nothing(string field, string value)
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);

        var result = await CreateService().RecordAgentCreateAsync(
            AgentPayload("call-1", 1, (nameof(JobChangeField.RefA), "ok"), (field, value)), CancellationToken.None);

        Assert.False(result.Success);
        await using var ctx = CreateContext();
        Assert.Equal(0, await ctx.TucJobChangeRequests.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(nameof(JobChangeField.Speed), "express")]
    [InlineData(nameof(JobChangeField.PuTime), "not a time")]
    [InlineData(nameof(JobChangeField.DeliverBy), "")]
    public async Task RecordAgentCreateAsync_refuses_values_that_could_not_be_applied(string field, string value)
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);

        var result = await CreateService().RecordAgentCreateAsync(AgentPayload("call-1", 1, (field, value)),
            CancellationToken.None);

        Assert.False(result.Success);
        await using var ctx = CreateContext();
        Assert.Equal(0, await ctx.TucJobChangeRequests.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordAgentCreateAsync_refuses_a_second_pending_request_for_the_same_field()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);
        var service = CreateService();
        await service.RecordAgentCreateAsync(AgentPayload("call-1", 1, (nameof(JobChangeField.RefA), "PO-1")),
            CancellationToken.None);

        var result = await service.RecordAgentCreateAsync(AgentPayload("call-2", 1, (nameof(JobChangeField.RefA), "PO-2")),
            CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("pending", result.Message, StringComparison.OrdinalIgnoreCase);
        await using var ctx = CreateContext();
        Assert.Equal(1, await ctx.TucJobChangeRequests.CountAsync(cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RecordAgentCreateAsync_fails_with_no_changes()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);

        var result = await CreateService().RecordAgentCreateAsync(AgentPayload(), CancellationToken.None);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task ListPendingForApprovalAsync_includes_voice_agent_requests()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);
        var service = CreateService();
        await service.RecordAgentCreateAsync(AgentPayload("call-1", 1, (nameof(JobChangeField.RefA), "PO-1")),
            CancellationToken.None);

        var inbox = await service.ListPendingForApprovalAsync(50, CancellationToken.None);

        Assert.Equal("VoiceAgent", Assert.Single(inbox).Request.Origin);
    }

    [Fact]
    public async Task ApproveAsync_applies_a_voice_agent_request_without_contacting_a_peer()
    {
        await SeedJobAsync(unsetPartnerJobGuid: true);
        var service = CreateService();
        var created = await service.RecordAgentCreateAsync(AgentPayload("call-1", 1, (nameof(JobChangeField.RefA), "PO-1")),
            CancellationToken.None);

        var result = await service.ApproveAsync(created.Requests.Single().Id,
            new ApproveJobChangeRequestRequest { RequestId = created.Requests.Single().Id }, CancellationToken.None);

        Assert.True(result.Success);
        await using var ctx = CreateContext();
        Assert.Equal("PO-1", await ctx.TucJobs.Where(j => j.UcjbId == 1).Select(j => j.UcjbClientRefa).SingleAsync(cancellationToken: TestContext.Current.CancellationToken));
        await _partnerClient.DidNotReceiveWithAnyArgs().ForwardDecisionAsync(0, Guid.Empty, null!, null, CancellationToken.None);
    }

    [Fact]
    public async Task ListForJobAsync_hides_requests_for_a_job_outside_the_callers_scope()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        await CreateService().CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1, FieldName = nameof(JobChangeField.Quantity), RequestedValue = "9"
        }, CancellationToken.None);

        await SetJobNpAgentAsync(1, 88);
        var otherAgent = await CreateService(NpScope(77)).ListForJobAsync(1, CancellationToken.None);
        await SetJobNpAgentAsync(1, 77);
        var owningAgent = await CreateService(NpScope(77)).ListForJobAsync(1, CancellationToken.None);

        Assert.Empty(otherAgent);
        Assert.Single(owningAgent);
    }

    [Fact]
    public async Task Approve_Reject_Cancel_treat_a_request_outside_the_callers_scope_as_not_found()
    {
        await SeedJobAsync();
        await SeedPairingAsync();
        var created = await CreateService().CreateLocalAsync(new CreateJobChangeRequestRequest
        {
            JobId = 1, FieldName = nameof(JobChangeField.Quantity), RequestedValue = "9"
        }, CancellationToken.None);
        var id = created.Request!.Id;
        await SetJobNpAgentAsync(1, 88);
        var outsider = CreateService(NpScope(77));

        var approve = await outsider.ApproveAsync(id, new ApproveJobChangeRequestRequest { RequestId = id },
            CancellationToken.None);
        var reject = await outsider.RejectAsync(id, new RejectJobChangeRequestRequest { RequestId = id },
            CancellationToken.None);
        var cancel = await outsider.CancelAsync(id, new CancelJobChangeRequestRequest { RequestId = id },
            CancellationToken.None);

        Assert.All([approve, reject, cancel], r =>
        {
            Assert.False(r.Success);
            Assert.Equal("Change request not found", r.Message);
        });
        await using var ctx = CreateContext();
        var status = ctx.TucJobChangeRequests.Where(x => x.UjcrId == id).Select(x => x.UjcrStatus).Single();
        Assert.Equal("Pending", status);
    }

    private async Task SeedJobAsync(short initialQty = 3, decimal? initialAgreedRate = null,
        bool unsetPartnerJobGuid = false, string? initialNotes = "original notes",
        string? pickupLine1 = null, string? pickupLine2 = null,
        string? deliveryLine1 = null, string? deliveryLine2 = null,
        int? partnerPairingId = null, int? clientId = null, int status = (int)JobStatus.Dispatched)
    {
        await using var ctx = CreateContext();
        ctx.TucJobs.Add(new TucJob
        {
            UcjbId = 1,
            UcjbDate = DateTime.UtcNow,
            UcjbStatus = status,
            UcjbClientId = clientId,
            UcjbQty = initialQty,
            PartnerJobGuid = unsetPartnerJobGuid ? null : Guid.NewGuid(),
            PartnerPairingId = partnerPairingId,
            PartnerAgreedRate = initialAgreedRate,
            PickupAddressLine1 = pickupLine1,
            PickupAddressLine2 = pickupLine2,
            DeliveryAddressLine1 = deliveryLine1,
            DeliveryAddressLine2 = deliveryLine2
        });
        if (initialNotes is not null)
        {
            ctx.TucNotes.Add(new TucNote { JobId = 1, NoteTypeId = (int)NoteType.PickupNotes, NoteText = initialNotes });
        }

        await ctx.SaveChangesAsync();
    }

    private async Task<int> SeedPairingAsync(string partnerTenantId = "200", string status = "Active", int? clientId = null)
    {
        await using var ctx = CreateContext();
        var pairing = new IntMgrPartnerPairing
        {
            PartnerTenantId = partnerTenantId,
            PartnerTenantName = $"Peer {partnerTenantId}",
            PartnerBaseUrl = $"https://peer-{partnerTenantId}.example.com",
            Status = status,
            OwnerTenantId = "100",
            ClientId = clientId,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        ctx.IntMgrPartnerPairings.Add(pairing);
        await ctx.SaveChangesAsync();
        return pairing.Id;
    }

    private async Task<Guid?> GetPartnerJobGuidAsync(int jobId)
    {
        await using var ctx = CreateContext();
        return ctx.TucJobs.Where(j => j.UcjbId == jobId).Select(j => j.PartnerJobGuid).Single();
    }

    /// <summary>
    /// SQLite-friendly DespatchContext override: tweaks <c>UjcrRowVersion</c>'s value
    /// generation so EF includes it on INSERT (paired with the interceptor that fills
    /// the byte[]). Production code still uses the unmodified <see cref="DespatchContext"/>
    /// against SQL Server, which autofills the rowversion column.
    /// </summary>
    private sealed class TestDespatchContext : DespatchContext
    {
        public TestDespatchContext(DbContextOptions<DespatchContext> options) : base(options)
        {
        }

        public TestDespatchContext(DbContextOptions<DespatchContext> options, IScopeProvider scopeProvider)
            : base(options, scopeProvider)
        {
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<TucJobChangeRequest>()
                .Property(e => e.UjcrRowVersion)
                .ValueGeneratedNever();
        }
    }

    /// <summary>
    /// Pre-save hook that gives every Added entity's rowversion property a non-null
    /// byte[] when it would otherwise be inserted as NULL. SQLite-only concern; on
    /// SQL Server EF skips the column entirely and the server's rowversion type fills it.
    /// </summary>
    private sealed class RowVersionFillerInterceptor : SaveChangesInterceptor
    {
        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData,
            InterceptionResult<int> result)
        {
            FillEmptyRowVersions(eventData.Context);
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            FillEmptyRowVersions(eventData.Context);
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        private static void FillEmptyRowVersions(DbContext? context)
        {
            if (context is null)
            {
                return;
            }

            foreach (var entry in context.ChangeTracker.Entries())
            {
                if (entry.State != EntityState.Added)
                {
                    continue;
                }

                foreach (var prop in entry.Properties)
                {
                    if (prop.Metadata.IsConcurrencyToken
                        && prop.Metadata.ClrType == typeof(byte[])
                        && prop.CurrentValue is null)
                    {
                        prop.CurrentValue = new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 };
                    }
                }
            }
        }
    }
}