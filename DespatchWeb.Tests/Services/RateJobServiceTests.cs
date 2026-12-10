using System.Net;
using System.Text;
using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.Response;
using DespatchWeb.Services;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DespatchWeb.Tests.Services;

/// <summary>
/// Tests for RateJobService methods: RateJobNzAsync, RateJobUsAsync, GetJobRateNzAsync, GetJobRateUsAsync,
/// and related helpers. Bulk price tests are covered in RateJobServiceBulkPriceTests.
/// </summary>
public class RateJobServiceTests : IDisposable
{
    private readonly HttpClient _httpClient = new();
    private readonly IJobQueryRepository _jobQueryRepositoryMock = Substitute.For<IJobQueryRepository>();
    private readonly IJobCommandRepository _jobCommandRepositoryMock = Substitute.For<IJobCommandRepository>();
    private readonly IAccessorialChargeRepository _accessorialChargeRepositoryMock = Substitute.For<IAccessorialChargeRepository>();
    private readonly ITenantInfoService _tenantInfoServiceMock = Substitute.For<ITenantInfoService>();
    private readonly IHttpContextAccessor _httpContextAccessorMock = Substitute.For<IHttpContextAccessor>();
    private readonly IJobReportService _jobReportServiceMock = Substitute.For<IJobReportService>();

    private readonly IPricingPermissionService _pricingPermissionServiceMock =
        Substitute.For<IPricingPermissionService>();

    private readonly ITenantClock _clock = new FakeTenantClock(TestDates.Now);

    public RateJobServiceTests()
    {
        // By default, allow all job access in tests (internal user behavior)
        _pricingPermissionServiceMock.ValidateJobsAccessAsync(Arg.Any<IReadOnlyList<int>>())
            .Returns([]);

        // Default: US tenant
        _tenantInfoServiceMock.IsUsTenant().Returns(true);
        _tenantInfoServiceMock.UsesUsRating().Returns(true);

        // Set required environment variable for HERE Maps API calls
        Environment.SetEnvironmentVariable("HereMapsAPIKey", "test-api-key");
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        GC.SuppressFinalize(this);
    }

    private RateJobService CreateService(HttpClient? httpClient = null) => new(
        _jobQueryRepositoryMock,
        _jobCommandRepositoryMock,
        _accessorialChargeRepositoryMock,
        httpClient ?? _httpClient,
        _tenantInfoServiceMock,
        _httpContextAccessorMock,
        _jobReportServiceMock,
        _pricingPermissionServiceMock,
        _clock
    );

    private static HttpClient CreateMockHttpClient(HttpStatusCode statusCode, string content)
    {
        var handler = new MockHttpMessageHandler(statusCode, content);
        return new HttpClient(handler) { BaseAddress = new Uri("https://router.hereapi.com") };
    }

    private class MockHttpMessageHandler(HttpStatusCode statusCode, string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            });
    }

    [Theory]
    [InlineData(true, 42.5d, 42.5d)]
    [InlineData(true, 0d, 0d)]
    [InlineData(true, null, null)]
    [InlineData(false, 42.5d, null)]
    public void ResolveManualDistanceKm_IsSentOnlyWhenStaffSetTheDistance(bool isManual, double? stored, double? expected)
    {
        var dto = new JobRatingDetailsDtoNz
        {
            TotalDistanceIsManual = isManual,
            StoredTotalDistance = stored.HasValue ? (decimal)stored.Value : null
        };

        Assert.Equal(expected, RateJobService.ResolveManualDistanceKm(dto));
    }

    [Theory]
    // waited pickup, waited delivery, booked truck hours, expected TruckHours sent to rating
    [InlineData(30, 0, null, 30)]
    [InlineData(0, 45, null, 45)] // delivery-only waiting must reach rating, not just pickup
    [InlineData(30, 45, null, 75)]
    [InlineData(0, 0, null, null)]
    [InlineData(30, 45, 4, 4)] // an explicitly booked duration always wins
    public void ResolveTruckHours_FallsBackToBothWaitingLegs(
        int pickupWaitTime, int deliveryWaitTime, int? truckHours, int? expected)
    {
        var dto = new JobRatingDetailsDtoNz
        {
            PickupWaitTime = pickupWaitTime,
            DeliveryWaitTime = deliveryWaitTime,
            TruckHours = truckHours
        };

        Assert.Equal(expected, RateJobService.ResolveTruckHours(dto));
    }

    [Fact]
    public async Task RateJobNzAsync_NullJobDetails_ThrowsArgumentNullException()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<ArgumentNullException>(Act);
        return;

        Task Act() => service.RateJobNzAsync(null!);
    }

    [Fact]
    public async Task RateJobNzAsync_NullClientId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(clientId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("ClientId", ex.Message);
        return;

        Task Act() => service.RateJobNzAsync(jobDetails);
    }

    [Fact]
    public async Task RateJobNzAsync_NullFromId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(fromId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("FromId", ex.Message);
        return;

        Task Act() => service.RateJobNzAsync(jobDetails);
    }

    [Fact]
    public async Task RateJobNzAsync_NullToId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(toId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("ToId", ex.Message);
        return;

        Task Act() => service.RateJobNzAsync(jobDetails);
    }

    [Fact]
    public async Task RateJobNzAsync_NullSpeedId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(speedId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SpeedId", ex.Message);
        return;

        Task Act() => service.RateJobNzAsync(jobDetails);
    }

    [Fact]
    public async Task RateJobNzAsync_NullSizeId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(sizeId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SizeId", ex.Message);
        return;

        Task Act() => service.RateJobNzAsync(jobDetails);
    }

    [Fact]
    public async Task RateJobUsAsync_NullJobDetails_ThrowsArgumentNullException()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<ArgumentNullException>(Act);
        return;

        Task Act() => service.RateJobUsAsync(null!);
    }

    [Fact]
    public async Task RateJobUsAsync_NullSpeedId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidUsJobDetails(speedId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SpeedId", ex.Message);
        return;

        Task Act() => service.RateJobUsAsync(jobDetails);
    }

    [Fact]
    public async Task RateJobUsAsync_NullClientId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidUsJobDetails(clientId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("ClientId", ex.Message);
        return;

        Task Act() => service.RateJobUsAsync(jobDetails);
    }

    [Fact]
    public async Task RateJobUsAsync_NullSizeId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidUsJobDetails(sizeId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>(Act);
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SizeId", ex.Message);
        return;

        Task Act() => service.RateJobUsAsync(jobDetails);
    }

    private async Task<(RateJobUsDto? CapturedDto, JobRatingDetailsDto JobDetails)> RateNonFlightWithHereResponseAsync(string hereResponse)
    {
        var httpClient = CreateMockHttpClient(HttpStatusCode.OK, hereResponse);

        SetupNonFlightSpeed();

        RateJobUsDto? capturedDto = null;
        _jobCommandRepositoryMock.RateJobUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(callInfo =>
            {
                capturedDto = callInfo.Arg<RateJobUsDto>();
                return Task.CompletedTask;
            });

        var jobDetails = CreateValidUsJobDetails();

        var service = CreateService(httpClient);

        await service.RateJobUsAsync(jobDetails);
        return (capturedDto, jobDetails);
    }

    private const string TenMilesHereResponse =
        """{"routes":[{"sections":[{"transport":{"mode":"car"},"summary":{"length":16093}}]}]}""";

    private sealed class CountingHandler(string content) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            });
        }
    }

    private async Task<(RateJobUsDto Dto, int HereCalls)> RateWithStoredMilesAsync(JobRatingDetailsDto jobDetails)
    {
        var handler = new CountingHandler(TenMilesHereResponse);
        SetupNonFlightSpeed();
        RateJobUsDto? captured = null;
        _jobCommandRepositoryMock.RateJobUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(callInfo =>
            {
                captured = callInfo.Arg<RateJobUsDto>();
                return Task.CompletedTask;
            });
        var service = CreateService(new HttpClient(handler) { BaseAddress = new Uri("https://router.hereapi.com") });

        await service.RateJobUsAsync(jobDetails);

        return (captured!, handler.Calls);
    }

    private static string CurrentRouteKey(JobRatingDetailsDto d) =>
        PricingMilesRouteKey.Compute(d.PickupLat, d.PickupLong, d.DeliveryLat, d.DeliveryLong);


    [Fact]
    public async Task RateJobUsAsync_AustralianTenant_MeasuresTheRouteInKilometres()
    {
        // 16,093 m is 10 miles but 16 km: the Excelerator engine takes kilometres for Australia, as the api quote does
        _tenantInfoServiceMock.IsUsTenant().Returns(false);
        _tenantInfoServiceMock.UsesUsRating().Returns(true);

        var (dto, _) = await RateWithStoredMilesAsync(CreateValidUsJobDetails());

        Assert.Equal(16m, dto.TotalMiles);
    }

    [Fact]
    public async Task RateJobUsAsync_UsTenant_StillMeasuresTheRouteInMiles()
    {
        var (dto, _) = await RateWithStoredMilesAsync(CreateValidUsJobDetails());

        Assert.Equal(10m, dto.TotalMiles);
    }

    [Fact]
    public async Task RateJobUsAsync_StoredMilesWithMatchingRouteKey_UsesStoredMilesWithoutCallingHere()
    {
        var details = CreateValidUsJobDetails();
        details = details with { StoredTotalDistance = 92m, StoredTotalDistanceRouteKey = CurrentRouteKey(details) };

        var (dto, hereCalls) = await RateWithStoredMilesAsync(details);

        Assert.Equal(0, hereCalls);
        Assert.Equal(92m, dto.TotalMiles);
        Assert.False(dto.MilesMeasured);
    }

    [Fact]
    public async Task RateJobUsAsync_StoredMilesWithoutRouteKey_KeepsTheStoredMilesAndReportsKeyToStore()
    {
        var details = CreateValidUsJobDetails() with { StoredTotalDistance = 92m };

        var (dto, hereCalls) = await RateWithStoredMilesAsync(details);

        Assert.Equal(0, hereCalls);
        Assert.Equal(92m, dto.TotalMiles);
        Assert.True(dto.MilesMeasured);
        Assert.Equal(CurrentRouteKey(details), dto.MilesRouteKey);
    }

    [Fact]
    public async Task RateJobUsAsync_PointMovedSinceStoredMiles_MeasuresAgain()
    {
        var details = CreateValidUsJobDetails();
        details = details with { StoredTotalDistance = 92m, StoredTotalDistanceRouteKey = "stale-key" };

        var (dto, hereCalls) = await RateWithStoredMilesAsync(details);

        Assert.Equal(1, hereCalls);
        Assert.Equal(10m, dto.TotalMiles);
        Assert.True(dto.MilesMeasured);
    }

    [Fact]
    public async Task RateJobUsAsync_StoredMilesWithMatchingRouteKey_ReusesTheStoredOutsidePerimeterDistance()
    {
        var details = CreateValidUsJobDetails();
        details = details with { StoredTotalDistance = 92m, StoredTotalDistanceRouteKey = CurrentRouteKey(details), StoredOutsidePerimeterDistance = 124m };

        var (dto, _) = await RateWithStoredMilesAsync(details);

        Assert.Equal(124m, dto.StoredOutsideDistance);
    }

    [Fact]
    public async Task RateJobUsAsync_PointMovedSinceStoredMiles_DropsTheStoredOutsidePerimeterDistance()
    {
        var details = CreateValidUsJobDetails();
        details = details with { StoredTotalDistance = 92m, StoredTotalDistanceRouteKey = "stale-key", StoredOutsidePerimeterDistance = 124m };

        var (dto, _) = await RateWithStoredMilesAsync(details);

        Assert.Null(dto.StoredOutsideDistance);
    }

    [Fact]
    public async Task RateJobUsAsync_ManualMiles_AreKeptEvenWhenThePointMoved()
    {
        var details = CreateValidUsJobDetails() with
        {
            StoredTotalDistance = 92m,
            StoredTotalDistanceRouteKey = "stale-key",
            TotalDistanceIsManual = true
        };

        var (dto, hereCalls) = await RateWithStoredMilesAsync(details);

        Assert.Equal(0, hereCalls);
        Assert.Equal(92m, dto.TotalMiles);
        Assert.False(dto.MilesMeasured);
    }

    [Fact]
    public async Task RateJobUsAsync_ManualMilesOfZero_AreHonouredAsAnExplicitStaffValue()
    {
        var details = CreateValidUsJobDetails() with
        {
            StoredTotalDistance = 0m,
            TotalDistanceIsManual = true
        };

        var (dto, hereCalls) = await RateWithStoredMilesAsync(details);

        Assert.Equal(0, hereCalls);
        Assert.Equal(0m, dto.TotalMiles);
    }

    [Fact]
    public async Task RateJobUsAsync_RoadJobWithLinkedStops_PassesTheStopCountToRating()
    {
        var details = CreateValidUsJobDetails() with { ExtraStopOffs = 2, IsFlightSpeed = false };

        var (dto, _) = await RateWithStoredMilesAsync(details);

        Assert.Equal(2, dto.ExtraStopOffs);
    }

    [Fact]
    public async Task RateJobUsAsync_FlightJobWithLinkedStops_KeepsTheStopCountAtZero()
    {
        var details = CreateValidUsJobDetails() with { ExtraStopOffs = 2, IsFlightSpeed = true };
        _jobQueryRepositoryMock.GetClosestAirportsAsync(Arg.Any<decimal>(), Arg.Any<decimal>())
            .Returns([new AddressWithAgent { AirportId = 1, AgentId = 1, Latitude = 40m, Longitude = -74m }]);

        var (dto, _) = await RateWithStoredMilesAsync(details);

        Assert.Equal(0, dto.ExtraStopOffs);
    }

    [Fact]
    public async Task RateJobUsAsync_WhenApplyingDistanceRulesFails_StillKeepsTheRate()
    {
        _accessorialChargeRepositoryMock
            .ApplyDistanceRulesAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<bool>())
            .ThrowsAsync(new InvalidOperationException("EXECUTE permission was denied"));

        var (dto, _) = await RateWithStoredMilesAsync(CreateValidUsJobDetails());

        Assert.Equal(10m, dto.TotalMiles);
        await _jobCommandRepositoryMock.Received().RateJobUsAsync(Arg.Any<RateJobUsDto>());
    }

    [Fact]
    public async Task RateJobUsAsync_PrebookJob_IgnoresStoredMilesAndDoesNotAskToStore()
    {
        var details = CreateValidUsJobDetails();
        details = details with
        {
            IsPrebook = true,
            StoredTotalDistance = 92m,
            StoredTotalDistanceRouteKey = CurrentRouteKey(details)
        };

        var (dto, hereCalls) = await RateWithStoredMilesAsync(details);

        Assert.Equal(1, hereCalls);
        Assert.Equal(10m, dto.TotalMiles);
        Assert.False(dto.MilesMeasured);
        await _accessorialChargeRepositoryMock.DidNotReceive()
            .ApplyDistanceRulesAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<bool>());
    }

    [Fact]
    public void PricingMilesRouteKey_IsStableAndChangesWhenAPointMoves()
    {
        var key = PricingMilesRouteKey.Compute(40.7128m, -74.0060m, 40.7580m, -73.9855m);

        Assert.Equal(key, PricingMilesRouteKey.Compute(40.7128m, -74.0060m, 40.7580m, -73.9855m));
        Assert.Equal(key, PricingMilesRouteKey.Compute(40.712800m, -74.006000m, 40.758000m, -73.985500m));
        Assert.NotEqual(key, PricingMilesRouteKey.Compute(40.7129m, -74.0060m, 40.7580m, -73.9855m));
        Assert.NotEqual(key, PricingMilesRouteKey.Compute(40.7580m, -73.9855m, 40.7128m, -74.0060m));
        Assert.True(key.Length <= 64);
    }

    [Fact]
    public async Task RateJobUsAsync_NonFlightSpeed_CallsRateJobUsWithTotalMiles()
    {
        // Arrange - non-flight speed (GroupingId = 1, which is SpeedGrouping.Excelerator)
        const string hereResponse =
            """{"routes":[{"sections":[{"transport":{"mode":"car"},"summary":{"length":16093}}]}]}""";
        // Act
        var (capturedDto, jobDetails) = await RateNonFlightWithHereResponseAsync(hereResponse);

        // Assert
        await _jobCommandRepositoryMock.Received().RateJobUsAsync(Arg.Any<RateJobUsDto>());
        await _accessorialChargeRepositoryMock.Received(1)
            .ApplyDistanceRulesAsync(jobDetails.JobId, "System", false);
        Assert.NotNull(capturedDto);
        Assert.Equal(10m, capturedDto!.TotalMiles); // 16093 meters / 1609.344 = ~10 miles
        Assert.Equal(0m, capturedDto.FromMiles); // Non-flight should not have FromMiles
        Assert.Equal(0m, capturedDto.ToMiles); // Non-flight should not have ToMiles
        Assert.Equal(jobDetails.ClientId!.Value, capturedDto.ClientId);
        Assert.Equal(jobDetails.SpeedId!.Value, capturedDto.Speed);
        Assert.Equal(jobDetails.SizeId!.Value, capturedDto.Size);
        Assert.Equal(jobDetails.JobId, capturedDto.JobId);
    }

    [Fact]
    public async Task RateJobUsAsync_NonFlightSpeed_ZeroCoordinates_ReturnsTotalMilesZero()
    {
        // Arrange - zero coordinates bypass the HTTP call and return 0 miles
        SetupNonFlightSpeed();

        RateJobUsDto? capturedDto = null;
        _jobCommandRepositoryMock.RateJobUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(callInfo =>
            {
                capturedDto = callInfo.Arg<RateJobUsDto>();
                return Task.CompletedTask;
            });

        var jobDetails = CreateValidUsJobDetails(pickupLat: 0, pickupLong: 0, deliveryLat: 0, deliveryLong: 0);

        var service = CreateService();

        // Act
        await service.RateJobUsAsync(jobDetails);

        // Assert
        Assert.NotNull(capturedDto);
        Assert.Equal(0m, capturedDto!.TotalMiles);
    }

    [Fact]
    public async Task RateJobUsAsync_NonFlightSpeed_MultipleSections_SumsCarTransportOnly()
    {
        // Arrange - multiple sections, only car mode sections should be summed
        const string hereResponse = """
                                    {
                                        "routes": [{
                                            "sections": [
                                                {"transport": {"mode": "car"}, "summary": {"length": 16093}},
                                                {"transport": {"mode": "pedestrian"}, "summary": {"length": 5000}},
                                                {"transport": {"mode": "car"}, "summary": {"length": 16093}}
                                            ]
                                        }]
                                    }
                                    """;
        // Act
        var (capturedDto, jobDetails) = await RateNonFlightWithHereResponseAsync(hereResponse);

        // Assert - only car sections summed: 16093 + 16093 = 32186 meters = ~20 miles
        Assert.NotNull(capturedDto);
        Assert.Equal(20m, capturedDto!.TotalMiles);
    }

    [Fact]
    public async Task RateJobUsAsync_NonFlightSpeed_MapsAllFieldsCorrectly()
    {
        // Arrange
        SetupNonFlightSpeed();

        RateJobUsDto? capturedDto = null;
        _jobCommandRepositoryMock.RateJobUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(callInfo =>
            {
                capturedDto = callInfo.Arg<RateJobUsDto>();
                return Task.CompletedTask;
            });

        var jobDetails = new JobRatingDetailsDto
        {
            JobId = 42,
            ClientId = 10,
            SpeedId = 1,
            SizeId = 3,
            PickupLat = 0, // Zero coords to avoid HTTP call
            PickupLong = 0,
            DeliveryLat = 0,
            DeliveryLong = 0,
            FromZip = "10001",
            ToZip = "90210",
            Weight = 25.5,
            BookedDate = new DateTime(2026, 1, 15),
            DangerousGoods = true,
            TotalPallets = 2,
            ExtraStopOffs = 1,
            DryIceWeight = 5m,
            PickupWaitTime = 30,
            DeliveryWaitTime = 0,
            Quantity = 3,
            Cubic = 1.5m,
            IsPrebook = true,
            CalculateDimsOncePerJob = true,
            PreviousRate = 150.50m
        };

        var service = CreateService();

        // Act
        await service.RateJobUsAsync(jobDetails);

        // Assert
        Assert.NotNull(capturedDto);
        Assert.Equal(42, capturedDto!.JobId);
        Assert.Equal(10, capturedDto.ClientId);
        Assert.Equal(1, capturedDto.Speed);
        Assert.Equal(3, capturedDto.Size);
        Assert.Equal("10001", capturedDto.FromZip);
        Assert.Equal("90210", capturedDto.ToZip);
        Assert.Equal(25, capturedDto.Weight); // cast to int
        Assert.Equal(new DateTime(2026, 1, 15), capturedDto.Booked);
        Assert.True(capturedDto.DangerousGoods);
        Assert.Equal(2, capturedDto.TotalPallets);
        Assert.Equal(1, capturedDto.ExtraStopOffs);
        Assert.Equal(5, capturedDto.DryIceWeight);
        Assert.Equal(30, capturedDto.PickupWaitTime);
        Assert.Equal(3, capturedDto.Quantity);
        Assert.Equal(1.5m, capturedDto.Cubic);
        Assert.True(capturedDto.IsPrebook);
        Assert.True(capturedDto.CalculateDimsOncePerJob);
        Assert.Equal(150.50m, capturedDto.PreviousRate);
    }

    [Fact]
    public async Task RateJobUsAsync_FlightSpeed_GetsClosestAirportsAndCalculatesFromToMiles()
    {
        // Arrange - flight speed (GroupingId = 2 for US = SpeedGrouping.Flight)
        const string hereResponse =
            """{"routes":[{"sections":[{"transport":{"mode":"car"},"summary":{"length":8046}}]}]}""";
        var httpClient = CreateMockHttpClient(HttpStatusCode.OK, hereResponse);

        SetupFlightSpeed();

        var fromAirport = new AddressWithAgent
        {
            AirportId = 100, AgentId = 200,
            Latitude = 40.6413m, Longitude = -73.7781m,
            AirportCode = "JFK", City = "New York", State = "NY",
            StreetAddress = "JFK Airport"
        };
        var toAirport = new AddressWithAgent
        {
            AirportId = 101, AgentId = 201,
            Latitude = 33.9425m, Longitude = -118.4081m,
            AirportCode = "LAX", City = "Los Angeles", State = "CA",
            StreetAddress = "LAX Airport"
        };

        _jobQueryRepositoryMock.GetClosestAirportsAsync(40.7128m, -74.0060m)
            .Returns([fromAirport]);
        _jobQueryRepositoryMock.GetClosestAirportsAsync(34.0522m, -118.2437m)
            .Returns([toAirport]);

        RateJobUsDto? capturedDto = null;
        _jobCommandRepositoryMock.RateJobUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(callInfo =>
            {
                capturedDto = callInfo.Arg<RateJobUsDto>();
                return Task.CompletedTask;
            });

        var jobDetails = CreateValidUsJobDetails(speedId: 2, deliveryLat: 34.0522m, deliveryLong: -118.2437m);

        var service = CreateService(httpClient);

        // Act
        await service.RateJobUsAsync(jobDetails);

        // Assert - flight path calculates FromMiles and ToMiles separately
        await _jobQueryRepositoryMock.Received().GetClosestAirportsAsync(40.7128m, -74.0060m);
        await _jobQueryRepositoryMock.Received().GetClosestAirportsAsync(34.0522m, -118.2437m);

        Assert.NotNull(capturedDto);
        Assert.Equal(5m, capturedDto!.FromMiles); // 8046 meters / 1609.344 = ~5 miles
        Assert.Equal(5m, capturedDto.ToMiles); // Same mock response for both calls
        Assert.Equal(0m, capturedDto.TotalMiles); // Flight jobs do not set TotalMiles
        Assert.Equal(100, capturedDto.FromAirportId);
        Assert.Equal(101, capturedDto.ToAirportId);
        Assert.Equal(200, capturedDto.FromAgentId);
        Assert.Equal(201, capturedDto.ToAgentId);
    }

    [Fact]
    public async Task RateJobUsAsync_FlightSpeed_ZeroCoordinates_ReturnsZeroMiles()
    {
        // Arrange - flight speed with zero coords means airports are looked up with 0,0
        SetupFlightSpeed();

        var airport = new AddressWithAgent
        {
            AirportId = 1, AgentId = 1,
            Latitude = 0m, Longitude = 0m,
            AirportCode = "TST", City = "Test", State = "TS",
            StreetAddress = "Test"
        };

        _jobQueryRepositoryMock.GetClosestAirportsAsync(Arg.Any<decimal>(), Arg.Any<decimal>())
            .Returns([airport]);

        RateJobUsDto? capturedDto = null;
        _jobCommandRepositoryMock.RateJobUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(callInfo =>
            {
                capturedDto = callInfo.Arg<RateJobUsDto>();
                return Task.CompletedTask;
            });

        var jobDetails =
            CreateValidUsJobDetails(speedId: 2, pickupLat: 0, pickupLong: 0, deliveryLat: 0, deliveryLong: 0);

        var service = CreateService();

        // Act
        await service.RateJobUsAsync(jobDetails);

        // Assert - zero coords return 0 miles for both legs
        Assert.NotNull(capturedDto);
        Assert.Equal(0m, capturedDto!.FromMiles);
        Assert.Equal(0m, capturedDto.ToMiles);
    }

    [Fact]
    public async Task GetJobRateNzAsync_NullJobDetails_ThrowsArgumentNullException()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                        throw new InvalidOperationException());
        return;

        Task<ApiRerate> Act() => service.GetJobRateNzAsync(null!);
    }

    [Fact]
    public async Task GetJobRateNzAsync_NullClientId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(clientId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("ClientId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateNzAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateNzAsync_NullFromId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(fromId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("FromId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateNzAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateNzAsync_NullToId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(toId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("ToId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateNzAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateNzAsync_NullSpeedId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(speedId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SpeedId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateNzAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateNzAsync_NullSizeId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidNzJobDetails(sizeId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SizeId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateNzAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateUsAsync_NullJobDetails_ThrowsArgumentNullException()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                        throw new InvalidOperationException());
        return;

        Task<ApiRerate> Act() => service.GetJobRateUsAsync(null!);
    }

    [Fact]
    public async Task GetJobRateUsAsync_NullSpeedId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidUsJobDetails(speedId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SpeedId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateUsAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateUsAsync_NullClientId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidUsJobDetails(clientId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("ClientId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateUsAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateUsAsync_NullSizeId_ThrowsArgumentNullException()
    {
        var service = CreateService();
        var jobDetails = CreateValidUsJobDetails(sizeId: null);

        var ex = await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<ApiRerate>>?)Act ??
                                                                 throw new InvalidOperationException());
        Assert.Equal("jobDetails", ex.ParamName);
        Assert.Contains("SizeId", ex.Message);
        return;

        Task<ApiRerate> Act() => service.GetJobRateUsAsync(jobDetails);
    }

    [Fact]
    public async Task GetJobRateUsAsync_ValidJob_ReturnsRateFromRepository()
    {
        // Arrange
        SetupNonFlightSpeed();

        _jobQueryRepositoryMock.GetJobRateUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(250.75m);

        var jobDetails = CreateValidUsJobDetails(pickupLat: 0, pickupLong: 0, deliveryLat: 0, deliveryLong: 0);

        var service = CreateService();

        // Act
        var rate = await service.GetJobRateUsAsync(jobDetails);

        // Assert
        Assert.Equal(250.75m, rate.Rate);
        await _jobQueryRepositoryMock.Received().GetJobRateUsAsync(Arg.Any<RateJobUsDto>());
    }

    [Fact]
    public async Task GetJobRateUsAsync_ValidJob_PassesCorrectFieldsToRepository()
    {
        // Arrange
        SetupNonFlightSpeed();

        RateJobUsDto? capturedDto = null;
        _jobQueryRepositoryMock.GetJobRateUsAsync(Arg.Any<RateJobUsDto>())
            .Returns(callInfo =>
            {
                capturedDto = callInfo.Arg<RateJobUsDto>();
                return 100m;
            });

        var jobDetails = new JobRatingDetailsDto
        {
            JobId = 99,
            ClientId = 5,
            SpeedId = 1,
            SizeId = 2,
            PickupLat = 0,
            PickupLong = 0,
            DeliveryLat = 0,
            DeliveryLong = 0,
            FromZip = "30301",
            ToZip = "60601",
            Weight = 10.0,
            Quantity = 2,
            Cubic = 0.5m,
            IsPrebook = false,
            DangerousGoods = false,
            BookedDate = new DateTime(2026, 6, 1)
        };

        var service = CreateService();

        // Act
        await service.GetJobRateUsAsync(jobDetails);

        // Assert
        Assert.NotNull(capturedDto);
        Assert.Equal(99, capturedDto!.JobId);
        Assert.Equal(5, capturedDto.ClientId);
        Assert.Equal(1, capturedDto.Speed);
        Assert.Equal(2, capturedDto.Size);
        Assert.Equal("30301", capturedDto.FromZip);
        Assert.Equal("60601", capturedDto.ToZip);
        Assert.Equal(10, capturedDto.Weight);
        Assert.Equal(2, capturedDto.Quantity);
        Assert.Equal(0.5m, capturedDto.Cubic);
        Assert.False(capturedDto.IsPrebook);
    }

    [Fact]
    public async Task RateJobUsAsync_EmptyRouteSections_ReturnsTotalMilesZero()
    {
        // Arrange - route response with no sections
        const string hereResponse = """{"routes":[{"sections":[]}]}""";
        // Act
        var (capturedDto, jobDetails) = await RateNonFlightWithHereResponseAsync(hereResponse);

        // Assert
        Assert.NotNull(capturedDto);
        Assert.Equal(0m, capturedDto!.TotalMiles);
    }

    [Fact]
    public async Task RateJobUsAsync_NullRoutesInResponse_ReturnsTotalMilesZero()
    {
        // Arrange - route response with null routes
        const string hereResponse = """{"routes":null}""";
        // Act
        var (capturedDto, jobDetails) = await RateNonFlightWithHereResponseAsync(hereResponse);

        // Assert
        Assert.NotNull(capturedDto);
        Assert.Equal(0m, capturedDto!.TotalMiles);
    }

    [Fact]
    public async Task RateJobUsAsync_EmptyRoutesArray_ReturnsTotalMilesZero()
    {
        // Arrange
        const string hereResponse = """{"routes":[]}""";
        // Act
        var (capturedDto, jobDetails) = await RateNonFlightWithHereResponseAsync(hereResponse);

        // Assert
        Assert.NotNull(capturedDto);
        Assert.Equal(0m, capturedDto!.TotalMiles);
    }

    [Fact]
    public async Task ApplyBulkPriceUpdateAsync_JobsWithVoidTrue_CallsUpdateJobVoidStatusAsync()
    {
        // Arrange
        var fileMock = CreateMockFile("test.csv", string.Empty);
        _jobReportServiceMock.ParseBulkPriceFileAsync(fileMock)
            .Returns([
                new JobManualPriceModel { Id = 1, Amount = 100m, Void = true },
                new JobManualPriceModel { Id = 2, Amount = 200m, Void = true }
            ]);

        _jobQueryRepositoryMock.GetJobCurrentAmountsAsync(Arg.Any<IReadOnlyList<int>>())
            .Returns(new Dictionary<int, JobCurrentAmountInfo>
            {
                [1] = new() { JobId = 1, JobNo = "JOB-001", Amount = 50m },
                [2] = new() { JobId = 2, JobNo = "JOB-002", Amount = 100m }
            });

        var service = CreateService();

        // Act
        await service.ApplyBulkPriceUpdateAsync(fileMock, "gross");

        // Assert
        await _jobCommandRepositoryMock.Received().UpdateJobVoidStatusAsync(
            Arg.Is<List<int>>(ids => ids!.Count == 2 && ids.Contains(1) && ids.Contains(2)));
    }

    [Fact]
    public async Task ApplyBulkPriceUpdateAsync_NoVoidJobs_DoesNotCallUpdateJobVoidStatusAsync()
    {
        // Arrange
        var fileMock = CreateMockFile("test.csv", string.Empty);
        _jobReportServiceMock.ParseBulkPriceFileAsync(fileMock)
            .Returns([
                new JobManualPriceModel { Id = 1, Amount = 100m, Void = false },
                new JobManualPriceModel { Id = 2, Amount = 200m, Void = null }
            ]);

        _jobQueryRepositoryMock.GetJobCurrentAmountsAsync(Arg.Any<IReadOnlyList<int>>())
            .Returns(new Dictionary<int, JobCurrentAmountInfo>
            {
                [1] = new() { JobId = 1, JobNo = "JOB-001", Amount = 50m },
                [2] = new() { JobId = 2, JobNo = "JOB-002", Amount = 100m }
            });

        var service = CreateService();

        // Act
        await service.ApplyBulkPriceUpdateAsync(fileMock, "gross");

        // Assert
        await _jobCommandRepositoryMock.DidNotReceive().UpdateJobVoidStatusAsync(Arg.Any<IReadOnlyList<int>>());
    }

    [Fact]
    public async Task ApplyBulkPriceUpdateAsync_MixedVoidAndNonVoid_OnlyVoidsMarkedJobs()
    {
        // Arrange
        var fileMock = CreateMockFile("test.csv", string.Empty);
        _jobReportServiceMock.ParseBulkPriceFileAsync(fileMock)
            .Returns([
                new JobManualPriceModel { Id = 1, Amount = 100m, Void = true },
                new JobManualPriceModel { Id = 2, Amount = 200m, Void = false },
                new JobManualPriceModel { Id = 3, Amount = 300m, Void = true }
            ]);

        _jobQueryRepositoryMock.GetJobCurrentAmountsAsync(Arg.Any<IReadOnlyList<int>>())
            .Returns(new Dictionary<int, JobCurrentAmountInfo>
            {
                [1] = new() { JobId = 1, JobNo = "JOB-001", Amount = 50m },
                [2] = new() { JobId = 2, JobNo = "JOB-002", Amount = 100m },
                [3] = new() { JobId = 3, JobNo = "JOB-003", Amount = 150m }
            });

        var service = CreateService();

        // Act
        await service.ApplyBulkPriceUpdateAsync(fileMock, "gross");

        // Assert
        await _jobCommandRepositoryMock.Received().UpdateJobVoidStatusAsync(
            Arg.Is<List<int>>(ids => ids!.Count == 2 && ids.Contains(1) && ids.Contains(3) && !ids.Contains(2)));
    }

    [Fact]
    public async Task ApplyBulkPriceUpdateAsync_InaccessibleJobs_ThrowsUnauthorizedAccessException()
    {
        // Arrange
        var fileMock = CreateMockFile("test.csv", string.Empty);
        _jobReportServiceMock.ParseBulkPriceFileAsync(fileMock)
            .Returns([
                new JobManualPriceModel { Id = 1, Amount = 100m },
                new JobManualPriceModel { Id = 2, Amount = 200m }
            ]);

        // Return inaccessible job IDs
        _pricingPermissionServiceMock.ValidateJobsAccessAsync(Arg.Any<IReadOnlyList<int>>())
            .Returns([1, 2]);

        var service = CreateService();

        // Assert
        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>((Func<Task<BulkPricePreviewResponse>>?)Act ??
                                                                       throw new InvalidOperationException());
        Assert.Contains("do not have access", ex.Message);
        return;

        // Act
        Task<BulkPricePreviewResponse> Act() => service.ApplyBulkPriceUpdateAsync(fileMock, "gross");
    }

    [Fact]
    public async Task ApplyBulkPriceUpdateAsync_SomeInaccessibleJobs_ThrowsWithJobList()
    {
        // Arrange
        var fileMock = CreateMockFile("test.csv", string.Empty);
        _jobReportServiceMock.ParseBulkPriceFileAsync(fileMock)
            .Returns([
                new JobManualPriceModel { Id = 1, Amount = 100m },
                new JobManualPriceModel { Id = 2, Amount = 200m },
                new JobManualPriceModel { Id = 3, Amount = 300m }
            ]);

        // Only job 2 is inaccessible
        _pricingPermissionServiceMock.ValidateJobsAccessAsync(Arg.Any<IReadOnlyList<int>>())
            .Returns([2]);

        var service = CreateService();

        // Assert
        var ex = await Assert.ThrowsAsync<UnauthorizedAccessException>((Func<Task<BulkPricePreviewResponse>>?)Act ??
                                                                       throw new InvalidOperationException());
        Assert.Contains("2", ex.Message);
        return;

        // Act
        Task<BulkPricePreviewResponse> Act() => service.ApplyBulkPriceUpdateAsync(fileMock, "gross");
    }

    [Fact]
    public async Task RateJobUsAsync_HereMapsApiFailure_ThrowsApplicationException()
    {
        // Arrange - HTTP 500 from HERE Maps
        var httpClient = CreateMockHttpClient(HttpStatusCode.InternalServerError, "Server Error");

        SetupNonFlightSpeed();

        var jobDetails = CreateValidUsJobDetails();

        var service = CreateService(httpClient);

        // Assert - exception propagates
        await Assert.ThrowsAsync<ApplicationException>(Act);
        return;

        // Act
        Task Act() => service.RateJobUsAsync(jobDetails);
    }

    private static JobRatingDetailsDtoNz CreateValidNzJobDetails(
        int? clientId = 10, int? fromId = 100, int? toId = 200, int? speedId = 1, int? sizeId = 1) => new()
    {
        JobId = 1,
        ClientId = clientId,
        FromId = fromId,
        ToId = toId,
        SpeedId = speedId,
        SizeId = sizeId,
        JobType = JobType.Active,
        PickupLat = -36.8485m,
        PickupLong = 174.7633m,
        DeliveryLat = -36.8509m,
        DeliveryLong = 174.7645m,
        Quantity = 1,
        Weight = 5.0
    };

    private static JobRatingDetailsDto CreateValidUsJobDetails(
        int? clientId = 10, int? speedId = 1, int? sizeId = 1,
        decimal pickupLat = 40.7128m, decimal pickupLong = -74.0060m,
        decimal deliveryLat = 40.7580m, decimal deliveryLong = -73.9855m) => new()
    {
        JobId = 1,
        ClientId = clientId,
        SpeedId = speedId,
        SizeId = sizeId,
        PickupLat = pickupLat,
        PickupLong = pickupLong,
        DeliveryLat = deliveryLat,
        DeliveryLong = deliveryLong,
        FromZip = "10001",
        ToZip = "10019",
        Weight = 5.0,
        Quantity = 1,
        BookedDate = new DateTime(2026, 1, 1)
    };

    private void SetupNonFlightSpeed() =>
        _jobQueryRepositoryMock.GetJobTypeByIdAsync(Arg.Any<int>())
            .Returns(new TucJobType
            {
                UcjtId = 1,
                UcjtName = "Same Day",
                Grouping = new TucJobTypeGrouping { GroupingId = 1, GroupingName = "Standard" }
            });

    private void SetupFlightSpeed() =>
        _jobQueryRepositoryMock.GetJobTypeByIdAsync(Arg.Any<int>())
            .Returns(new TucJobType
            {
                UcjtId = 2,
                UcjtName = "Flight",
                Grouping = new TucJobTypeGrouping { GroupingId = (int)SpeedGrouping.Flight, GroupingName = "Flight" }
            });

    private static IFormFile CreateMockFile(string fileName, string content)
    {
        var fileMock = Substitute.For<IFormFile>();
        var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));

        fileMock.FileName.Returns(fileName);
        fileMock.Length.Returns(stream.Length);
        fileMock.OpenReadStream().Returns(stream);
        fileMock.CopyToAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => stream.CopyToAsync(callInfo.Arg<Stream>()!));

        return fileMock;
    }
}