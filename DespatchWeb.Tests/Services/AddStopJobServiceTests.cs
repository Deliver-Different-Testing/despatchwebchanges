using DespatchWeb.EntityClasses;
using DespatchWeb.Enums;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Tests.Infrastructure;
using DespatchWeb.Services;
using NSubstitute;
using Serilog;
using Serilog.Core;
using Serilog.Events;

// EditAddressDialogViewModel is in DespatchWeb.Models namespace (JobViewModel.cs)

namespace DespatchWeb.Tests.Services;

/// <summary>
/// Unit tests for AddStopJobService - tests extra stop job creation for live and recurring jobs.
/// </summary>
[Collection(SerilogGlobalLoggerCollection.Name)]
public class AddStopJobServiceTests
{
    private readonly IJobQueryRepository _jobQueryRepositoryMock = Substitute.For<IJobQueryRepository>();
    private readonly IJobCommandRepository _jobCommandRepositoryMock = Substitute.For<IJobCommandRepository>();
    private readonly ITenantInfoService _tenantInfoServiceMock = Substitute.For<ITenantInfoService>();
    private readonly IAddressLookupService _addressLookupMock = Substitute.For<IAddressLookupService>();
    private readonly ILinkedStopMilesService _linkedStopMilesMock = Substitute.For<ILinkedStopMilesService>();
    private readonly FakeTenantClock _clock = new(TestDates.Now);
    private TucJob _createdStopJob = new();
    private TucJobBooking _createdStopBooking = new();

    private AddStopJobService CreateService() => new(
        _jobQueryRepositoryMock,
        _jobCommandRepositoryMock,
        _tenantInfoServiceMock,
        _clock,
        _addressLookupMock,
        _linkedStopMilesMock
    );

    [Fact]
    public async Task AddStopInsertJobAsync_NullRequest_ThrowsArgumentNullException()
    {
        // Arrange
        var service = CreateService();

        // Assert
        await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<int>>?)Act ?? throw new InvalidOperationException());
        return;

        // Act
        async Task<int> Act() => await service.AddStopInsertJobAsync(null!);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_JobNotFound_ThrowsArgumentNullException()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();

        _jobQueryRepositoryMock.GetByIdAsync<TucJob>(request.JobId)
            .Returns((TucJob)null!);

        // Assert
        await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<int>>?)Act ?? throw new InvalidOperationException());
        return;

        // Act
        async Task<int> Act() => await service.AddStopInsertJobAsync(request);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_NoShipmentDetails_ThrowsArgumentNullException()
    {
        // Arrange
        var service = CreateService();
        var request = new AddStopRequest
        {
            JobId = 1,
            PickUpAddress = new EditAddressDialogViewModel(),
            DeliveryAddress = new EditAddressDialogViewModel()
        };

        _jobQueryRepositoryMock.GetByIdAsync<TucJob>(request.JobId)
            .Returns(CreateParentJob());

        // Assert
        await Assert.ThrowsAsync<ArgumentNullException>((Func<Task<int>>?)Act ?? throw new InvalidOperationException());
        return;

        // Act
        async Task<int> Act() => await service.AddStopInsertJobAsync(request);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_ValidRequest_CreatesNewJob()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();
        const int newJobId = 999;

        SetupSuccessfulMocks(request, parentJob, newJobId);

        // Act
        var result = await service.AddStopInsertJobAsync(request);

        // Assert
        Assert.Equal(newJobId, result);
        await _jobCommandRepositoryMock.Received().CreateMinimalTucJobAsync(
            Arg.Is<CreateMinimalTucJobInputModel>(m => m!.JobNumber.StartsWith(parentJob.UcjbNumber)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SetsFixedAmount()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert - Amount set via SP input, CourierPayment set post-load
        await _jobCommandRepositoryMock.Received().CreateMinimalTucJobAsync(
            Arg.Is<CreateMinimalTucJobInputModel>(m => m!.Amount == 20m),
            Arg.Any<CancellationToken>());
        Assert.Equal(10m, _createdStopJob.CourierPayment);
    }

    [Theory]
    [InlineData(null)]
    [InlineData((byte)1)]
    [InlineData((byte)2)]
    [InlineData((byte)3)]
    public async Task AddStopInsertJobAsync_StopInheritsTheParentLegRole(byte? parentRole)
    {
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();
        parentJob.NationwideLegRole = parentRole;

        SetupSuccessfulMocks(request, parentJob, 999);

        await service.AddStopInsertJobAsync(request);

        Assert.Equal(parentRole, _createdStopJob.NationwideLegRole);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_LogsHardCodedChargeForImpactReview()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();
        SetupSuccessfulMocks(request, parentJob, 999);
        _tenantInfoServiceMock.GetCurrentTenantId().Returns("otgcargo");
        var sink = new CapturingSink();
        var previous = Log.Logger;
        Log.Logger = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        try
        {
            await service.AddStopInsertJobAsync(request);
        }
        finally
        {
            Log.Logger = previous;
        }

        var entry = Assert.Single(sink.Events, e => e.MessageTemplate.Text.StartsWith("AddStopCharge"));
        Assert.Equal("otgcargo", entry.Properties["Tenant"].ToString().Trim('"'));
        Assert.Equal(parentJob.UcjbId.ToString(), entry.Properties["ParentJobId"].ToString());
        Assert.Equal("20", entry.Properties["ChargedAmount"].ToString());
        Assert.Equal("10", entry.Properties["ChargedCourierPayment"].ToString());
    }

    private sealed class CapturingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_CreatesPricingBreakdown()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        await _jobCommandRepositoryMock.Received().AddEntityAsync(Arg.Is<PricingBreakdown>(p =>
            p!.ChargeAmount == 20m &&
            p.CostAmount == 10m &&
            p.ChargeName == "Extra Stop"));
    }

    private static DD_fncJob_StopChargeBasisResult SetBasis(
        decimal? extraStop = 37.5m, decimal? extraStopDp = 18m, bool fuel = false, bool courierFuel = false) => new()
    {
        HasSet = true,
        ExtraChargeID = 25,
        ExtraStop = extraStop,
        ExtraStopDP = extraStopDp,
        ApplyExtraStopFuel = fuel,
        ApplyExtraStopCourierFuel = courierFuel,
        Mfv = 0.2m,
        CourierFuelPercentage = 0.1m
    };

    private async Task<List<PricingBreakdown>> AddStopWithBasisAsync(DD_fncJob_StopChargeBasisResult? basis)
    {
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();
        SetupSuccessfulMocks(request, parentJob, 999);
        _jobQueryRepositoryMock.GetStopChargeBasisAsync(parentJob.UcjbId).Returns(basis);

        await CreateService().AddStopInsertJobAsync(request);

        return _jobCommandRepositoryMock.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(IJobCommandRepository.AddEntityAsync))
            .Select(c => c.GetArguments()[0])
            .OfType<PricingBreakdown>()
            .ToList();
    }

    [Fact]
    public async Task AddStopInsertJobAsync_RecalculatesTheFamilysStopMiles()
    {
        await AddStopWithBasisAsync(null);

        await _linkedStopMilesMock.Received(1).RecalculateAsync(1);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WhenMilesCannotBeStored_StillAddsTheStop()
    {
        _linkedStopMilesMock.RecalculateAsync(Arg.Any<int>()).Returns<Task>(_ => throw new InvalidOperationException("HERE down"));

        var lines = await AddStopWithBasisAsync(null);

        Assert.Single(lines);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_NoExtraChargeSet_UsesTwentyAndTen()
    {
        var lines = await AddStopWithBasisAsync(new DD_fncJob_StopChargeBasisResult { HasSet = false, ExtraStop = 99m, ExtraStopDP = 99m });

        var line = Assert.Single(lines);
        Assert.Equal(("Extra Stop", 20m, 10m), (line.ChargeName, line.ChargeAmount, line.CostAmount));
        Assert.Equal(10m, _createdStopJob.CourierPayment);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_ParentOnSet25_UsesTheSetsFigures()
    {
        var lines = await AddStopWithBasisAsync(SetBasis());

        var line = Assert.Single(lines);
        Assert.Equal(("Extra Stop", 37.5m, 18m), (line.ChargeName, line.ChargeAmount, line.CostAmount));
        Assert.Equal(18m, _createdStopJob.CourierPayment);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SetWithNullExtraStop_ChargesZeroNotTheFallback()
    {
        var lines = await AddStopWithBasisAsync(SetBasis(extraStop: null, extraStopDp: null));

        var line = Assert.Single(lines);
        Assert.Equal((0m, 0m), (line.ChargeAmount, line.CostAmount));
    }

    [Fact]
    public async Task AddStopInsertJobAsync_FuelFlagsOn_AddsExtraStopFuelLine()
    {
        var lines = await AddStopWithBasisAsync(SetBasis(fuel: true, courierFuel: true));

        var fuel = Assert.Single(lines, l => l.ChargeName == "Extra Stop Fuel");
        Assert.Equal((7.5m, 1.8m), (fuel.ChargeAmount, fuel.CostAmount));
        Assert.Equal(1.8m, _createdStopJob.CourierFuel);
        Assert.Equal(7.5m, _createdStopJob.FuelSurchargeAmount);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_FuelFlagsOff_AddsNoFuelLine()
    {
        var lines = await AddStopWithBasisAsync(SetBasis());

        Assert.DoesNotContain(lines, l => l.ChargeName.Contains("Fuel"));
        Assert.Equal(0m, _createdStopJob.CourierFuel);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WithJobNotes_CreatesNote()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.JobNotes = "Test note";
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        await _jobCommandRepositoryMock.Received().AddEntityAsync(Arg.Is<TucNote>(n =>
            n!.JobId == parentJob.UcjbId &&
            n.NoteText == "Test note" &&
            n.NoteTypeId == (int)NoteType.InternalNote));
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WithoutJobNotes_DoesNotCreateNote()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.JobNotes = null;
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        await _jobCommandRepositoryMock
            .Received(0)
            .AddEntityAsync(Arg.Any<TucNote>());
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SetsAttentionFlagToTrue()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        Assert.True(_createdStopJob.UcjbAttention);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SetsRatedManuallyToTrue()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        Assert.True(_createdStopJob.RatedManually);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SetsParentIdFromJob()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        Assert.Equal(parentJob.UcjbId, _createdStopJob.ParentId);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WithExistingParentId_UsesExistingParentId()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();
        parentJob.ParentId = 500;

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        Assert.Equal(500, _createdStopJob.ParentId);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WithPackages_CreatesPackages()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.Quantity = 3;
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        await _jobCommandRepositoryMock.Received().AddPackagesToJobAsync(
            parentJob.UcjbId,
            Arg.Is<List<TucJobItem>>(items => items!.Count == 3));
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WithPackages_SplitsWeightAcrossLines()
    {
        // Arrange — 3 units, 100kg total: 33.3333 + 33.3333 + 33.3334
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.Quantity = 3;
        request.PickUpAddress.ShipmentDetails.Weight = 100;
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert — lines sum to the stop's total weight, not total x quantity
        await _jobCommandRepositoryMock.Received().AddPackagesToJobAsync(
            parentJob.UcjbId,
            Arg.Is<List<TucJobItem>>(items => items!.Count == 3 && Math.Abs(items.Sum(i => i.Weight) - 100) < 0.00001));
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WithPackages_LastLineTakesRoundingRemainder()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.Quantity = 3;
        request.PickUpAddress.ShipmentDetails.Weight = 100;
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        await service.AddStopInsertJobAsync(request);

        await _jobCommandRepositoryMock.Received().AddPackagesToJobAsync(
            parentJob.UcjbId,
            Arg.Is<List<TucJobItem>>(items =>
                items!.Count == 3
                && Math.Abs(items[0].Weight - 33.3333) < 1e-9
                && Math.Abs(items[1].Weight - 33.3333) < 1e-9
                && Math.Abs(items[2].Weight - 33.3334) < 1e-9));
    }

    [Fact]
    public async Task AddStopInsertJobAsync_WithPackages_TinyWeight_NeverProducesNegativeLine()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.Quantity = 5;
        request.PickUpAddress.ShipmentDetails.Weight = 0.0003;
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        await service.AddStopInsertJobAsync(request);

        await _jobCommandRepositoryMock.Received().AddPackagesToJobAsync(
            parentJob.UcjbId,
            Arg.Is<List<TucJobItem>>(items => items!.Count == 5 && items.All(i => i.Weight >= 0)));
    }

    [Fact]
    public async Task AddStopInsertJobAsync_FirstStop_AppendsLetterA()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();
        parentJob.UcjbNumber = "JOB001";

        SetupSuccessfulMocks(request, parentJob, 999);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        await _jobCommandRepositoryMock.Received().CreateMinimalTucJobAsync(
            Arg.Is<CreateMinimalTucJobInputModel>(m => m!.JobNumber == "JOB001a"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddStopInsertJobAsync_StopAExists_AppendsLetterB()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();
        parentJob.UcjbNumber = "JOB001";

        SetupSuccessfulMocks(request, parentJob, 999);
        _jobQueryRepositoryMock.JobNumberExistsAsync("JOB001a")
            .Returns(true);
        _jobQueryRepositoryMock.JobNumberExistsAsync("JOB001b")
            .Returns(false);

        // Act
        await service.AddStopInsertJobAsync(request);

        // Assert
        await _jobCommandRepositoryMock.Received().CreateMinimalTucJobAsync(
            Arg.Is<CreateMinimalTucJobInputModel>(m => m!.JobNumber == "JOB001b"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddStopInsertJobAsync_AllSuffixesExhausted_ThrowsInvalidOperationException()
    {
        // Arrange
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        _jobQueryRepositoryMock.GetByIdAsync<TucJob>(request.JobId)
            .Returns(parentJob);
        _jobQueryRepositoryMock.JobNumberExistsAsync(Arg.Any<string>())
            .Returns(true); // All suffixes taken

        // Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>((Func<Task<int>>?)Act ?? throw new InvalidOperationException());
        Assert.Contains("Unable to generate unique job number", ex.Message);
        return;

        // Act
        async Task<int> Act() => await service.AddStopInsertJobAsync(request);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SpFailure_ThrowsInvalidOperationException()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        _jobQueryRepositoryMock.GetByIdAsync<TucJob>(request.JobId)
            .Returns(parentJob);
        _jobQueryRepositoryMock.JobNumberExistsAsync(Arg.Any<string>())
            .Returns(false);
        _tenantInfoServiceMock.GetContactId().Returns(1);
        _jobCommandRepositoryMock.CreateMinimalTucJobAsync(
                Arg.Any<CreateMinimalTucJobInputModel>(), Arg.Any<CancellationToken>())
            .Returns(new CreateMinimalTucJobResponse { Success = false, Message = "SP error" });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>((Func<Task<int>>?)Act ?? throw new InvalidOperationException());
        Assert.Contains("Failed to create stop job", ex.Message);
        return;

        async Task<int> Act() => await service.AddStopInsertJobAsync(request);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SpReturnsNullJobId_ThrowsInvalidOperationException()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        _jobQueryRepositoryMock.GetByIdAsync<TucJob>(request.JobId)
            .Returns(parentJob);
        _jobQueryRepositoryMock.JobNumberExistsAsync(Arg.Any<string>())
            .Returns(false);
        _tenantInfoServiceMock.GetContactId().Returns(1);
        _jobCommandRepositoryMock.CreateMinimalTucJobAsync(
                Arg.Any<CreateMinimalTucJobInputModel>(), Arg.Any<CancellationToken>())
            .Returns(new CreateMinimalTucJobResponse { Success = true, JobId = null });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>((Func<Task<int>>?)Act ?? throw new InvalidOperationException());
        Assert.Contains("Failed to create stop job", ex.Message);
        return;

        async Task<int> Act() => await service.AddStopInsertJobAsync(request);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_SetsConstantFieldsOnCreatedJob()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        await service.AddStopInsertJobAsync(request);

        Assert.False(_createdStopJob.DisplayInDespatch);
        Assert.Equal(152, _createdStopJob.UcjbTo);
        Assert.Equal(13, _createdStopJob.JobRelationshipTypeId);
        Assert.Equal(0m, _createdStopJob.CourierFuel);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_CopiesWeightFromExtras()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.Weight = 7.5;
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        await service.AddStopInsertJobAsync(request);

        Assert.Equal(7.5, _createdStopJob.UcjbWeight);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_ZeroQuantity_DoesNotCreatePackages()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        request.PickUpAddress.ShipmentDetails.Quantity = 0;
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        await service.AddStopInsertJobAsync(request);

        await _jobCommandRepositoryMock.DidNotReceive().AddPackagesToJobAsync(
            Arg.Any<int>(), Arg.Any<List<TucJobItem>>());
    }

    [Fact]
    public async Task AddStopInsertJobAsync_ShipmentDetailsFallback_UsesDeliveryAddress()
    {
        var service = CreateService();
        var request = new AddStopRequest
        {
            JobId = 1,
            PickUpAddress = new EditAddressDialogViewModel(),
            DeliveryAddress = new EditAddressDialogViewModel
            {
                ShipmentDetails = new ShipmentDetails
                {
                    Weight = 3.0,
                    Quantity = 2,
                    ContactName = "Delivery Contact",
                    ContactMobile = "0299999999"
                }
            }
        };
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);

        var result = await service.AddStopInsertJobAsync(request);

        Assert.Equal(999, result);
        Assert.Equal(3.0, _createdStopJob.UcjbWeight);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_CalculatesRawAmountFromRepository()
    {
        var service = CreateService();
        var request = CreateValidRequest();
        var parentJob = CreateParentJob();

        SetupSuccessfulMocks(request, parentJob, 999);
        _jobQueryRepositoryMock.GetNationwideServiceRawPriceAsync(
                Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<int?>(),
                Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<float?>(),
                Arg.Any<int?>(), Arg.Any<int?>())
            .Returns(42m);

        await service.AddStopInsertJobAsync(request);

        Assert.Equal(42m, _createdStopJob.RawAmount);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_DeliveryAddressHasCoordinates_UsesThemWithoutGeocoding()
    {
        var request = CreateDeliveryRequest(lat: -36.9m, lng: 174.8m);
        SetupSuccessfulMocks(request, CreateParentJobWithDeliveryCoordinates(), 999);

        await CreateService().AddStopInsertJobAsync(request);

        Assert.Equal(-36.9m, _createdStopJob.DeliveryLatitude);
        Assert.Equal(174.8m, _createdStopJob.DeliveryLongitude);
        await _addressLookupMock.DidNotReceive().GeocodeAddressAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task AddStopInsertJobAsync_ZeroCoordinates_AreTreatedAsMissingAndGeocoded()
    {
        var request = CreateDeliveryRequest(lat: 0m, lng: 0m);
        SetupSuccessfulMocks(request, CreateParentJobWithDeliveryCoordinates(), 999);
        _addressLookupMock.GeocodeAddressAsync("5 Stop Rd, Auckland")
            .Returns(new Position { Lat = -36.5, Lng = 174.5 });

        await CreateService().AddStopInsertJobAsync(request);

        Assert.Equal(-36.5m, _createdStopJob.DeliveryLatitude);
        Assert.Equal(174.5m, _createdStopJob.DeliveryLongitude);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_NoCoordinates_GeocodesDeliveryAddress()
    {
        var request = CreateDeliveryRequest();
        SetupSuccessfulMocks(request, CreateParentJobWithDeliveryCoordinates(), 999);
        _addressLookupMock.GeocodeAddressAsync("5 Stop Rd, Auckland")
            .Returns(new Position { Lat = -36.5, Lng = 174.5 });

        await CreateService().AddStopInsertJobAsync(request);

        Assert.Equal(-36.5m, _createdStopJob.DeliveryLatitude);
        Assert.Equal(174.5m, _createdStopJob.DeliveryLongitude);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_GeocodeFindsNothing_KeepsParentCoordinates()
    {
        var request = CreateDeliveryRequest();
        SetupSuccessfulMocks(request, CreateParentJobWithDeliveryCoordinates(), 999);
        _addressLookupMock.GeocodeAddressAsync(Arg.Any<string>()).Returns((Position?)null);

        await CreateService().AddStopInsertJobAsync(request);

        Assert.Equal(-37m, _createdStopJob.DeliveryLatitude);
        Assert.Equal(175m, _createdStopJob.DeliveryLongitude);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_GeocodeThrows_StillCreatesStopWithParentCoordinates()
    {
        var request = CreateDeliveryRequest();
        SetupSuccessfulMocks(request, CreateParentJobWithDeliveryCoordinates(), 999);
        _addressLookupMock.GeocodeAddressAsync(Arg.Any<string>()).Returns<Position?>(_ => throw new HttpRequestException("HERE down"));

        var id = await CreateService().AddStopInsertJobAsync(request);

        Assert.Equal(999, id);
        Assert.Equal(-37m, _createdStopJob.DeliveryLatitude);
    }

    [Fact]
    public async Task AddStopInsertJobAsync_NoDeliveryAddressText_DoesNotGeocode()
    {
        var request = CreateValidRequest();
        SetupSuccessfulMocks(request, CreateParentJobWithDeliveryCoordinates(), 999);

        await CreateService().AddStopInsertJobAsync(request);

        await _addressLookupMock.DidNotReceive().GeocodeAddressAsync(Arg.Any<string>());
        Assert.Equal(-37m, _createdStopJob.DeliveryLatitude);
    }

    private static AddStopRequest CreateDeliveryRequest(decimal? lat = null, decimal? lng = null) => new()
    {
        JobId = 1,
        PickUpAddress = new EditAddressDialogViewModel
        {
            ShipmentDetails = new ShipmentDetails { Weight = 5.5, Quantity = 1, ContactName = "John Doe", ContactMobile = "0211234567" }
        },
        DeliveryAddress = new EditAddressDialogViewModel
        {
            AddressLine1 = "5 Stop Rd",
            AddressLine2 = "Auckland",
            Latitude = lat,
            Longitude = lng
        }
    };

    private static TucJob CreateParentJobWithDeliveryCoordinates()
    {
        var job = CreateParentJob();
        job.DeliveryLatitude = -37m;
        job.DeliveryLongitude = 175m;
        return job;
    }

    private static AddStopRequest CreateValidRequest() => new()
    {
        JobId = 1,
        PickUpAddress = new EditAddressDialogViewModel
        {
            ShipmentDetails = new ShipmentDetails
            {
                Weight = 5.5,
                Quantity = 1,
                ContactName = "John Doe",
                ContactMobile = "0211234567"
            }
        },
        DeliveryAddress = new EditAddressDialogViewModel()
    };

    private static TucJob CreateParentJob() => new()
    {
        UcjbId = 1,
        UcjbNumber = "JOB001",
        UcjbDate = TestDates.Today,
        UcjbTime = TestDates.Today.AddHours(10),
        UcjbClientId = 1,
        UcjbStatus = 1,
        UcjbFrom = 100,
        UcjbFromAddr = "123 Origin St",
        UcjbTo = 200,
        UcjbToAddr = "456 Dest Ave",
        UcjbSpeed = 1,
        UcjbSize = 1
    };

    private void SetupSuccessfulMocks(AddStopRequest request, TucJob parentJob, int newJobId)
    {
        _createdStopJob = new TucJob { UcjbId = newJobId };

        _jobQueryRepositoryMock.GetByIdAsync<TucJob>(request.JobId)
            .Returns(parentJob);
        _jobQueryRepositoryMock.JobNumberExistsAsync(Arg.Any<string>())
            .Returns(false);
        _jobQueryRepositoryMock.GetNationwideServiceRawPriceAsync(
                Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<int?>(),
                Arg.Any<int?>(), Arg.Any<int?>(), Arg.Any<float?>(),
                Arg.Any<int?>(), Arg.Any<int?>())
            .Returns(15m);
        _tenantInfoServiceMock.GetStaffId()
            .Returns(1);
        _tenantInfoServiceMock.GetContactId()
            .Returns(1);

        _jobCommandRepositoryMock.CreateMinimalTucJobAsync(
                Arg.Any<CreateMinimalTucJobInputModel>(), Arg.Any<CancellationToken>())
            .Returns(new CreateMinimalTucJobResponse { Success = true, JobId = newJobId });
        _jobQueryRepositoryMock.GetByIdAsync<TucJob>(newJobId)
            .Returns(_createdStopJob);
        _jobCommandRepositoryMock.AddEntityAsync(Arg.Any<TucNote>())
            .Returns(Task.CompletedTask);
        _jobCommandRepositoryMock.AddEntityAsync(Arg.Any<PricingBreakdown>())
            .Returns(Task.CompletedTask);
        _jobCommandRepositoryMock.AddPackagesToJobAsync(Arg.Any<int>(), Arg.Any<List<TucJobItem>>())
            .Returns(Task.CompletedTask);
        _jobCommandRepositoryMock.SaveChangesAsync()
            .Returns(Task.CompletedTask);
    }

}
