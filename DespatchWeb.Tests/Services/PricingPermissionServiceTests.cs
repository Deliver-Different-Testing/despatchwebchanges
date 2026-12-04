using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Services;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace DespatchWeb.Tests.Services;

/// <summary>
/// Unit tests for PricingPermissionService - tests authorization/access control for pricing operations.
/// </summary>
public class PricingPermissionServiceTests : IAsyncDisposable
{
    private readonly SqliteTestDatabase _db = new();
    private readonly IDbContextFactory<DespatchContext> _contextFactoryMock;
    private readonly ITenantInfoService _tenantInfoServiceMock = Substitute.For<ITenantInfoService>();
    private readonly IClientRepository _clientRepositoryMock = Substitute.For<IClientRepository>();
    private readonly IScopeProvider _scopeProviderMock = Substitute.For<IScopeProvider>();
    private static readonly int[] Expected = [100, 101];

    public PricingPermissionServiceTests()
    {
        _contextFactoryMock = _db.CreateFactoryMock();

        // Create tblJob view that maps to tucJob table for query compatibility
        // The service queries TblJobs (keyless view) which needs to read from the tucJob table
        using var command = _db.Connection.CreateCommand();
        command.CommandText = """
                              CREATE VIEW IF NOT EXISTS tblJob AS
                              SELECT
                                  ucjbID AS JobId,
                                  ucjbNumber AS Number,
                                  ucjbClientID AS ClientId,
                                  NULL AS ClientCode,
                                  ucjbCourierID AS CourierID,
                                  ucjbDate AS Date,
                                  ucjbTime AS Time,
                                  ucjbSpeed AS Speed,
                                  ucjbFrom AS FromSuburbId,
                                  ucjbTo AS ToSuburbId,
                                  ucjbAmount AS Amount,
                                  NULL AS Locked,
                                  NULL AS Month,
                                  NULL AS Year,
                                  NULL AS OurRef,
                                  0 AS JobDone,
                                  ucjbVoid AS Void,
                                  NULL AS Podname,
                                  NULL AS JobTypeId,
                                  NULL AS LatePickUp,
                                  NULL AS LateDelivery,
                                  NULL AS CompletedTime,
                                  NULL AS DispatchDate,
                                  NULL AS DispatchTime,
                                  NULL AS DispatcherId,
                                  NULL AS ZoneCount,
                                  0 AS RtnJob,
                                  NULL AS PickUpTime,
                                  ucjbStatus AS Status,
                                  NULL AS Rebate,
                                  NULL AS Weight,
                                  NULL AS Quantity,
                                  ucjbFromAddr AS FromAddress,
                                  ucjbToAddr AS ToAddress,
                                  ucjbNotes AS Notes,
                                  NULL AS ClientReferenceA,
                                  NULL AS ClientReferenceB,
                                  NULL AS Recipient,
                                  NULL AS Size,
                                  NULL AS ClientNotes,
                                  NULL AS InternalNotes,
                                  NULL AS OperatorId,
                                  NULL AS ChargeType,
                                  0 AS FuelSurchargeAmount,
                                  NULL AS Km,
                                  0 AS SaturdayDelivery,
                                  NULL AS Type,
                                  NULL AS Contact,
                                  NULL AS ToSpecial,
                                  0 AS Cbd,
                                  NULL AS FlightDetails,
                                  0 AS Van,
                                  0 AS Attention,
                                  NULL AS PickupFrom,
                                  NULL AS RefJobId,
                                  NULL AS ContactPhone,
                                  0 AS [Return],
                                  0 AS RemoteJob,
                                  NULL AS InvoiceNo,
                                  NULL AS ContactId,
                                  0 AS LatePickupNotificationHasBeenSent,
                                  NULL AS WhenLatePickupNotificationSent,
                                  0 AS LateDeliveryNotificationHasBeenSent,
                                  NULL AS WhenLateDeliveryNotificationSent,
                                  NULL AS ProofOfDelivery,
                                  NULL AS ProofOfDeliveryEmail,
                                  NULL AS ProofOfDeliveryMobile,
                                  0 AS PodnotificationHasBeenSent,
                                  NULL AS WhenPodnotificationSent,
                                  NULL AS PickupFromContact,
                                  NULL AS PickupFromPhone,
                                  NULL AS DeliverToContact,
                                  NULL AS DeliverToPhone,
                                  NULL AS DeliverToPrivateBusiness,
                                  NULL AS LeaveNotHomeId,
                                  0 AS RuralDelivery,
                                  NULL AS PickUpSignature,
                                  NULL AS DeliverySignature,
                                  NULL AS PickUpLongitude,
                                  NULL AS PickUpLatitude,
                                  NULL AS DeliveryLongitude,
                                  NULL AS DeliveryLatitude,
                                  NULL AS WaitedPickUp,
                                  NULL AS WaitedDelivery,
                                  NULL AS DesiredJobTypeId,
                                  NULL AS AcceptedJobTypeID,
                                  0 AS Direct,
                                  NULL AS OriginalSpeedId,
                                  NULL AS NotifiedJobTypeId,
                                  NULL AS UndeliverableLocationId,
                                  JobRelationshipTypeId,
                                  ParentId,
                                  NULL AS InformationParentId,
                                  RootParentId,
                                  NULL AS Sequence,
                                  NULL AS MobileSend,
                                  NULL AS SendTime,
                                  NULL AS ExternalCodingId,
                                  NULL AS ExternalCourierCodingId,
                                  NULL AS Ppdexclusiveamount,
                                  NULL AS Gstrate,
                                  0 AS Truck,
                                  NULL AS Dgclass,
                                  NULL AS Dgdocument,
                                  NULL AS TextRef1,
                                  NULL AS TextRef2,
                                  NULL AS TextRef3,
                                  NULL AS TextRef4,
                                  NULL AS FromAddressExtras,
                                  NULL AS FromAddressStreetName,
                                  NULL AS FromAddressExtras2,
                                  NULL AS ToAddressExtras,
                                  NULL AS ToAddressStreetName,
                                  NULL AS ToAddressExtras2,
                                  NULL AS ClientReferenceC,
                                  NULL AS Gssamount,
                                  NULL AS RawAmount,
                                  NULL AS Gssconnote,
                                  NULL AS GsstrackingUrl,
                                  NULL AS JobTrackingNotificationHasBeenSent,
                                  NULL AS WhenJobTrackingNotificationSent,
                                  NULL AS TrackingMethod,
                                  NULL AS TrackingEmail,
                                  NULL AS TrackingMobile,
                                  0 AS RatedManually,
                                  NULL AS DeliveryPhoto,
                                  NULL AS DeliveryGps,
                                  NULL AS RunName,
                                  NULL AS RawBaseAmount,
                                  NULL AS CourierPercentage,
                                  NULL AS CourierPayment,
                                  NULL AS CourierFuel,
                                  NULL AS CourierBonus,
                                  NULL AS CourierPercentageOverride,
                                  NULL AS Duration,
                                  NULL AS TruckHours,
                                  NULL AS TruckStartTime,
                                  NULL AS ShopId,
                                  NULL AS ShopRef1,
                                  NULL AS ShopRef2,
                                  NULL AS ShopRef3,
                                  NULL AS ShopRef4,
                                  NULL AS ShopRef5,
                                  NULL AS DepotId,
                                  NULL AS Barcode,
                                  NULL AS StorageState,
                                  NULL AS DeliveryState,
                                  NULL AS InternalStatus,
                                  NULL AS FollowupTime,
                                  NULL AS Reprice,
                                  NULL AS VanOk,
                                  NULL AS SourceId,
                                  NULL AS InvoiceProcessId,
                                  NULL AS LoggedInContactId,
                                  NULL AS BulkParentId,
                                  PickupAddressLine1,
                                  PickupAddressLine2,
                                  PickupAddressLine3,
                                  PickupAddressLine4,
                                  PickupAddressLine5,
                                  PickupAddressLine6,
                                  PickupAddressLine7,
                                  PickupAddressLine8,
                                  DeliveryAddressLine1,
                                  DeliveryAddressLine2,
                                  DeliveryAddressLine3,
                                  DeliveryAddressLine4,
                                  DeliveryAddressLine5,
                                  DeliveryAddressLine6,
                                  DeliveryAddressLine7,
                                  DeliveryAddressLine8,
                                  NULL AS ToAirportId,
                                  NULL AS FromAirportId,
                                  NULL AS DryIceWeight,
                                  NULL AS DeliverByTime,
                                  NULL AS AgentID,
                                  NULL AS Connote,
                                  NULL AS PickupTimeZoneId,
                                  NULL AS DeliverByTimeZoneId,
                                  NULL AS TotalDistance,
                                  NULL AS PickUpWindowMins,
                                  NULL AS DeliverByWindowMins,
                                  NULL AS MasterCourierId,
                                  NULL AS SubContractorPercentage,
                                  NULL AS SubContractorFuelPercentage,
                                  NULL AS SubContractorBonusPercentage,
                                  NULL AS PickRunOrder,
                                  NULL AS Archived,
                                  NULL AS DimensionsType,
                                  NULL AS OutForDelivery
                              FROM tucJob
                              """;
        command.ExecuteNonQuery();
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _db.DisposeAsync();
    }

    private DespatchContext CreateContext() => _db.CreateContext();

    private PricingPermissionService CreateService() => new(
        _tenantInfoServiceMock,
        _clientRepositoryMock,
        _contextFactoryMock,
        _scopeProviderMock
    );

    private void SetupScope(int clientTypeId, int? npAgentId = null) =>
        _scopeProviderMock.Scope.Returns(new ScopeContext(ClientTypeId: clientTypeId, ClientId: null, NpAgentId: npAgentId));

    private async Task SeedJobAsync(int jobId, int? clientId = 1)
    {
        await using var context = CreateContext();
        context.TucJobs.Add(new TucJob
        {
            UcjbId = jobId,
            UcjbClientId = clientId,
            UcjbNumber = $"JOB-{jobId}"
        });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private void SetupAsStaff(int clientTypeId = (int)ClientType.Tenant, int staffId = 0)
    {
        SetupScope(clientTypeId);
        _tenantInfoServiceMock.GetStaffId().Returns(staffId);
        _tenantInfoServiceMock.GetContactId().Returns(0);
    }

    private void SetupAsContact(int contactId, List<int> accessibleClientIds, int staffId = 0)
    {
        SetupScope((int)ClientType.Customer);
        _tenantInfoServiceMock.GetStaffId().Returns(staffId);
        _tenantInfoServiceMock.GetContactId().Returns(contactId);
        _clientRepositoryMock.ClientContactsAsync(contactId)
            .Returns(accessibleClientIds.Select(id => new Suggestion { Id = id, Text = $"Client {id}" }).ToList());
    }

    private void SetupAsUnauthenticated()
    {
        _tenantInfoServiceMock.GetStaffId().Returns(0);
        _tenantInfoServiceMock.GetContactId().Returns(0);
    }

    [Fact]
    public async Task CanModifyPricesAsync_ReturnsTrue()
    {
        var service = CreateService();
        var result = await service.CanModifyPricesAsync();
        Assert.True(result);
    }

    [Fact]
    public async Task CanBulkUpdatePricesAsync_ReturnsTrue()
    {
        var service = CreateService();
        var result = await service.CanBulkUpdatePricesAsync();
        Assert.True(result);
    }

    [Fact]
    public async Task CanModifyPriceBreakdownAsync_ReturnsTrue()
    {
        var service = CreateService();
        var result = await service.CanModifyPriceBreakdownAsync();
        Assert.True(result);
    }

    // A network partner is shown their own pay in the job detail modal but must never be able to
    // write pricing. Every price-mutation endpoint on JobController gates on these two checks.
    [Fact]
    public async Task NetworkPartner_CannotModifyPricesOrBreakdown()
    {
        SetupScope((int)ClientType.NetworkPartner, npAgentId: 42);
        var service = CreateService();

        Assert.False(await service.CanModifyPricesAsync());
        Assert.False(await service.CanModifyPriceBreakdownAsync());
        Assert.False(await service.CanBulkUpdatePricesAsync());
    }

    // A network partner must not be able to export/download anything containing tenant revenue -
    // the job search CSV, client jobs report or price detail report all carry ucjbAmount/RawBaseAmount.
    [Fact]
    public async Task NetworkPartner_CannotExportPricing()
    {
        SetupScope((int)ClientType.NetworkPartner, npAgentId: 42);
        var service = CreateService();

        Assert.False(await service.CanExportPricingAsync());
    }

    [Theory]
    [InlineData((int)ClientType.Internal)]
    [InlineData((int)ClientType.Customer)]
    [InlineData((int)ClientType.Tenant)]
    [InlineData((int)ClientType.DfrntAdmin)]
    public async Task NonPartnerScopes_CanStillModifyPricing(int clientTypeId)
    {
        SetupScope(clientTypeId);
        var service = CreateService();

        Assert.True(await service.CanModifyPricesAsync());
        Assert.True(await service.CanModifyPriceBreakdownAsync());
        Assert.True(await service.CanExportPricingAsync());
    }

    [Theory]
    [InlineData((int)ClientType.Tenant)]
    [InlineData((int)ClientType.DfrntAdmin)]
    [InlineData((int)ClientType.Internal)]
    public async Task CanReportOnClients_Staff_AnyClient(int clientTypeId)
    {
        SetupAsStaff(clientTypeId);

        Assert.True(await CreateService().CanReportOnClientsAsync([7, 9]));
    }

    [Fact]
    public async Task CanReportOnClients_Contact_OwnClients_Allowed()
    {
        SetupAsContact(5, [7, 8]);

        Assert.True(await CreateService().CanReportOnClientsAsync([7]));
        Assert.True(await CreateService().CanReportOnClientsAsync([7, 8]));
    }

    [Fact]
    public async Task CanReportOnClients_Contact_AnotherClientsId_Denied()
    {
        SetupAsContact(5, [7]);

        Assert.False(await CreateService().CanReportOnClientsAsync([9]));
    }

    [Fact]
    public async Task CanReportOnClients_Contact_OneForeignIdAmongOwn_Denied()
    {
        SetupAsContact(5, [7]);

        Assert.False(await CreateService().CanReportOnClientsAsync([7, 9]));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new int[0])]
    public async Task CanReportOnClients_Contact_NoClientChosen_Allowed(int[] ids)
    {
        SetupAsContact(5, [7]);

        Assert.True(await CreateService().CanReportOnClientsAsync(ids));
    }

    [Fact]
    public async Task CanReportOnClients_ContactWithNoClients_Denied()
    {
        SetupAsContact(5, []);

        Assert.False(await CreateService().CanReportOnClientsAsync([7]));
    }

    [Fact]
    public async Task CanReportOnClients_Unauthenticated_Denied()
    {
        SetupScope((int)ClientType.Customer);
        SetupAsUnauthenticated();

        Assert.False(await CreateService().CanReportOnClientsAsync([7]));
    }
    [Theory]
    [InlineData("recalculate")]
    [InlineData("base")]
    [InlineData("gross")]
    public async Task CanUsePricingModeAsync_ValidMode_ReturnsTrue(string mode)
    {
        var service = CreateService();
        var result = await service.CanUsePricingModeAsync(mode);
        Assert.True(result);
    }

    [Theory]
    [InlineData("Recalculate")]
    [InlineData("BASE")]
    [InlineData("Gross")]
    public async Task CanUsePricingModeAsync_ValidModeCaseInsensitive_ReturnsTrue(string mode)
    {
        var service = CreateService();
        var result = await service.CanUsePricingModeAsync(mode);
        Assert.True(result);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("discount")]
    [InlineData("wholesale")]
    public async Task CanUsePricingModeAsync_InvalidMode_ReturnsFalse(string mode)
    {
        var service = CreateService();
        var result = await service.CanUsePricingModeAsync(mode);
        Assert.False(result);
    }

    [Fact]
    public async Task CanUsePricingModeAsync_NullMode_ReturnsFalse()
    {
        var service = CreateService();
        var result = await service.CanUsePricingModeAsync(null!);
        Assert.False(result);
    }

    [Fact]
    public async Task CanUsePricingModeAsync_EmptyMode_ReturnsFalse()
    {
        var service = CreateService();
        var result = await service.CanUsePricingModeAsync("");
        Assert.False(result);
    }

    [Theory]
    [InlineData("recalculate")]
    [InlineData("base")]
    [InlineData("gross")]
    public void ValidatePricingMode_ValidModes_DoesNotThrow(string mode)
    {
        var service = CreateService();
        Act();
        return;
        void Act() => service.ValidatePricingMode(mode);
    }

    [Theory]
    [InlineData("Recalculate")]
    [InlineData("BASE")]
    [InlineData("GROSS")]
    public void ValidatePricingMode_CaseInsensitive_DoesNotThrow(string mode)
    {
        var service = CreateService();
        Act();
        return;
        void Act() => service.ValidatePricingMode(mode);
    }

    [Fact]
    public void ValidatePricingMode_InvalidMode_ThrowsArgumentException()
    {
        var service = CreateService();
        var ex = Assert.Throws<ArgumentException>((Action?)Act ?? throw new InvalidOperationException());
        Assert.Contains("Invalid pricing mode", ex.Message);
        Assert.Contains("invalid", ex.Message);
        return;
        void Act() => service.ValidatePricingMode("invalid");
    }

    [Fact]
    public void ValidatePricingMode_NullMode_ThrowsArgumentException()
    {
        var service = CreateService();
        var ex = Assert.Throws<ArgumentException>((Action?)Act ?? throw new InvalidOperationException());
        Assert.Contains("Pricing mode is required", ex.Message);
        return;
        void Act() => service.ValidatePricingMode(null!);
    }

    [Fact]
    public void ValidatePricingMode_EmptyMode_ThrowsArgumentException()
    {
        var service = CreateService();
        var ex = Assert.Throws<ArgumentException>((Action?)Act ?? throw new InvalidOperationException());
        Assert.Contains("Pricing mode is required", ex.Message);
        return;
        void Act() => service.ValidatePricingMode("");
    }

    [Theory]
    [InlineData((int)ClientType.Tenant)]
    [InlineData((int)ClientType.DfrntAdmin)]
    [InlineData((int)ClientType.Internal)]
    public async Task ValidateJobAccessAsync_TenantOrDfAdminWithNoStaffId_AllowedWithoutContactLookup(int clientTypeId)
    {
        SetupAsStaff(clientTypeId, staffId: 0);
        var service = CreateService();

        await service.ValidateJobAccessAsync(999);

        await _clientRepositoryMock.DidNotReceiveWithAnyArgs().ClientContactsAsync(default);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_CustomerWithStaffId_ScopedToOwnClients()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1], staffId: 15);
        await SeedJobAsync(100, clientId: 2);
        var service = CreateService();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.ValidateJobAccessAsync(100));
        await _clientRepositoryMock.Received(1).ClientContactsAsync(10);
    }

    [Theory]
    [InlineData((int)ClientType.Tenant)]
    [InlineData((int)ClientType.DfrntAdmin)]
    [InlineData((int)ClientType.Internal)]
    public async Task ValidateJobsAccessAsync_TenantOrDfAdminWithNoStaffId_ReturnsEmptyWithoutContactLookup(int clientTypeId)
    {
        SetupAsStaff(clientTypeId, staffId: 0);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([1, 2]);

        Assert.Empty(result);
        await _clientRepositoryMock.DidNotReceiveWithAnyArgs().ClientContactsAsync(default);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_CustomerWithStaffId_ScopedToOwnClients()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1], staffId: 15);
        await SeedJobAsync(100, clientId: 2);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([100]);

        Assert.Equal([100], result);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_StaffUser_AlwaysAllowed()
    {
        SetupAsStaff();
        var service = CreateService();

        await Act();
        return;

        async Task Act() => await service.ValidateJobAccessAsync(999);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_StaffUser_DoesNotQueryDatabase()
    {
        SetupAsStaff();
        var service = CreateService();

        await service.ValidateJobAccessAsync(1);

        await _contextFactoryMock.DidNotReceive().CreateDbContextAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ValidateJobAccessAsync_ContactWithAccess_DoesNotThrow()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1, 2, 3]);
        await SeedJobAsync(jobId: 100, clientId: 2);
        var service = CreateService();

        await Act();
        return;

        async Task Act() => await service.ValidateJobAccessAsync(100);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_ContactWithoutAccess_ThrowsUnauthorized()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1, 2]);
        await SeedJobAsync(jobId: 100, clientId: 99);
        var service = CreateService();

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(Act);
        Assert.Equal("Access denied to job 100", ex.Message);
        return;

        async Task Act() => await service.ValidateJobAccessAsync(100);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_ContactJobNotFound_ThrowsUnauthorizedWithNotFound()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1, 2]);
        var service = CreateService();

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(Act);
        Assert.Equal("Job 999 not found", ex.Message);
        return;

        async Task Act() => await service.ValidateJobAccessAsync(999);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_ContactNoClients_ThrowsUnauthorized()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: []);
        var service = CreateService();

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(Act);
        Assert.Equal("User has no accessible clients", ex.Message);
        return;

        async Task Act() => await service.ValidateJobAccessAsync(1);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_Unauthenticated_ThrowsUnauthorized()
    {
        SetupAsUnauthenticated();
        var service = CreateService();

        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>(Act);
        Assert.Equal("User not authenticated", ex.Message);
        return;

        async Task Act() => await service.ValidateJobAccessAsync(1);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_StaffUser_ReturnsEmptyList()
    {
        SetupAsStaff();
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([1, 2, 3]);
        Assert.Empty(result);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_ContactAllAccessible_ReturnsEmptyList()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1]);
        await SeedJobAsync(jobId: 100, clientId: 1);
        await SeedJobAsync(jobId: 101, clientId: 1);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([100, 101]);
        Assert.Empty(result);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_ContactSomeInaccessible_ReturnsInaccessibleIds()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1]);
        await SeedJobAsync(jobId: 100, clientId: 1);
        await SeedJobAsync(jobId: 101, clientId: 99);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([100, 101]);
        var single = Assert.Single(result);
        Assert.Equal(101, single);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_ContactAllInaccessible_ReturnsAllIds()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1]);
        await SeedJobAsync(jobId: 100, clientId: 99);
        await SeedJobAsync(jobId: 101, clientId: 99);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([100, 101]);
        Assert.Equivalent(Expected, result);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_ContactNoClients_ReturnsAllJobIds()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: []);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([1, 2, 3]);
        Assert.Equivalent(new[] { 1, 2, 3 }, result);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_EmptyList_ReturnsEmptyList()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1]);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([]);
        Assert.Empty(result);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_NullList_ReturnsEmptyList()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1]);
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync(null!);
        Assert.Empty(result);
    }

    [Fact]
    public async Task ValidateJobsAccessAsync_Unauthenticated_ReturnsAllJobIds()
    {
        SetupAsUnauthenticated();
        var service = CreateService();

        var result = await service.ValidateJobsAccessAsync([1, 2, 3]);
        Assert.Equivalent(new[] { 1, 2, 3 }, result);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_CalledTwice_CachesClientIds()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1]);
        await SeedJobAsync(jobId: 100, clientId: 1);
        await SeedJobAsync(jobId: 101, clientId: 1);
        var service = CreateService();

        await service.ValidateJobAccessAsync(100);
        await service.ValidateJobAccessAsync(101);

        // ClientContactsAsync should only be called once due to caching
        await _clientRepositoryMock.Received(1).ClientContactsAsync(10);
    }

    [Fact]
    public async Task ValidateJobAccessAsync_DifferentServiceInstances_NoSharedCache()
    {
        SetupAsContact(contactId: 10, accessibleClientIds: [1]);
        await SeedJobAsync(jobId: 100, clientId: 1);

        var service1 = CreateService();
        var service2 = CreateService();

        await service1.ValidateJobAccessAsync(100);
        await service2.ValidateJobAccessAsync(100);

        // Each service instance should call ClientContactsAsync separately
        await _clientRepositoryMock.Received(2).ClientContactsAsync(10);
    }
}
