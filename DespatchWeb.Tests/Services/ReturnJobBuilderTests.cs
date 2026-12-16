using DespatchWeb.Enums;
using DespatchWeb.Models;
using DespatchWeb.Models.Returns;
using DespatchWeb.Services;

namespace DespatchWeb.Tests.Services;

public class ReturnJobBuilderTests
{
    private static readonly DateTime Now = new(2026, 12, 16, 10, 30, 0);

    private static AddressViewModel Address(string company, decimal lat, decimal lng) => new()
    {
        AddressLine1 = company,
        AddressLine3 = "1 Test St",
        AddressLine5 = "Melbourne",
        AddressLine6 = "VIC",
        AddressLine7 = "3000",
        Latitude = lat,
        Longitude = lng
    };

    private static OutboundJob Outbound(Func<OutboundJob, OutboundJob>? tweak = null)
    {
        var job = new OutboundJob
        {
            Id = 500,
            Number = "E500",
            ClientId = 7,
            ContactId = 33,
            BookedBy = "Pat Booker",
            SpeedId = 4,
            VehicleSizeId = 2,
            TypeId = 2,
            RefA = "INV-1",
            RefB = "PO-9",
            Pickup = Address("Sender Pty", -37.8m, 144.9m),
            Delivery = Address("Receiver Pty", -37.9m, 145.1m),
            PickupContactName = "Sam Sender",
            PickupContactPhone = "0400 000 001",
            DeliverToContactName = "Rae Receiver",
            DeliverToContactPhone = "0400 000 002",
            Cubic = 0.2m,
            AccessorialChargeGroupId = 11
        };
        return tweak?.Invoke(job) ?? job;
    }

    private static ReturnJobDraft Build(OutboundJob? outbound = null, ReturnJobRequest? request = null,
        bool contactUsable = true) =>
        ReturnJobBuilder.Build(outbound ?? Outbound(), request ?? new ReturnJobRequest(), "E501", Now, 91, contactUsable);

    [Fact]
    public void Build_SwapsAddressesAndCarriesStoredPositions()
    {
        var draft = Build();

        Assert.Equal("Receiver Pty", draft.Input.FromAddress.AddressLine1);
        Assert.Equal("Sender Pty", draft.Input.ToAddress.AddressLine1);
        Assert.Equal(-37.9m, draft.Input.PickUpLatitude);
        Assert.Equal(145.1m, draft.Input.PickUpLongitude);
        Assert.Equal(-37.8m, draft.Input.DeliveryLatitude);
        Assert.Equal(144.9m, draft.Input.DeliveryLongitude);
        Assert.Equal(-37.9m, draft.Input.FromAddress.Latitude);
    }

    [Fact]
    public void Build_SwapsContactsAndPhonesWithTheirAddresses()
    {
        var draft = Build();

        Assert.Equal("Rae Receiver", draft.Input.FromContactName);
        Assert.Equal("0400 000 002", draft.Input.FromPhoneNumber);
        Assert.Equal("Sam Sender", draft.Input.ToContactName);
        Assert.Equal("0400 000 001", draft.Input.ToPhoneNumber);
    }

    [Fact]
    public void Build_KeepsTheOutboundsServiceVehicleAndAccount()
    {
        var draft = Build();

        Assert.Equal(7, draft.Input.ClientId);
        Assert.Equal(4, draft.Input.SpeedId);
        Assert.Equal(2, draft.Input.VehicleSizeId);
        Assert.Equal("E501", draft.Input.JobNumber);
        Assert.Equal(0m, draft.Input.Amount);
    }

    [Fact]
    public void Build_KeepsReferencesAndNamesTheOutboundInOurRef()
    {
        var draft = Build();

        Assert.Equal("INV-1", draft.Input.Reference);
        Assert.Equal("PO-9", draft.Input.ReferenceB);
        Assert.Equal("Return of E500", draft.Input.OurRef);
        Assert.Equal("Return of E500", draft.OurRef);
    }

    [Fact]
    public void Build_UsesTheOutboundsBookingContactWhenStillUsable()
    {
        var draft = Build();

        Assert.Equal(33, draft.ContactId);
        Assert.Equal("Pat Booker", draft.Input.BookedBy);
    }

    [Fact]
    public void Build_LeavesTheContactToTheAccountDefaultWhenOutboundContactIsGone()
    {
        var draft = Build(contactUsable: false);

        Assert.Null(draft.ContactId);
        Assert.False(string.IsNullOrWhiteSpace(draft.Input.BookedBy));
    }

    [Fact]
    public void Build_LeavesTheContactToTheAccountDefaultWhenOutboundHadNone()
    {
        var draft = Build(Outbound(o => o with { ContactId = null, BookedBy = null }));

        Assert.Null(draft.ContactId);
        Assert.False(string.IsNullOrWhiteSpace(draft.Input.BookedBy));
    }

    [Fact]
    public void Build_UsesTheDispatchersOverrides()
    {
        var request = new ReturnJobRequest
        {
            SpeedId = 9,
            VehicleSizeId = 5,
            ContactId = 44,
            RefA = "NEW-A",
            RefB = "NEW-B",
            ReadyTime = new DateTime(2026, 12, 17, 8, 0, 0),
            From = Address("Depot", -37.0m, 144.0m),
            To = Address("Elsewhere", -36.0m, 143.0m)
        };

        var draft = Build(request: request);

        Assert.Equal(9, draft.Input.SpeedId);
        Assert.Equal(5, draft.Input.VehicleSizeId);
        Assert.Equal(44, draft.ContactId);
        Assert.Equal("NEW-A", draft.Input.Reference);
        Assert.Equal("NEW-B", draft.Input.ReferenceB);
        Assert.Equal(new DateTime(2026, 12, 17, 8, 0, 0), draft.Input.Pickup);
        Assert.Equal("Depot", draft.Input.FromAddress.AddressLine1);
        Assert.Equal(-37.0m, draft.Input.PickUpLatitude);
        Assert.Equal("Elsewhere", draft.Input.ToAddress.AddressLine1);
        Assert.Equal(-36.0m, draft.Input.DeliveryLatitude);
    }

    [Fact]
    public void Build_ReadyNowInTenantTimeWhenNoReadyTimeGiven()
    {
        Assert.Equal(Now, Build().Input.Pickup);
        Assert.Equal(Now, Build().Input.TenantCurrentTime);
    }

    [Fact]
    public void Build_LinksBackToTheOutboundWithoutParentId()
    {
        var draft = Build();

        Assert.Equal(500, draft.InformationParentId);
    }

    [Fact]
    public void Build_RecordsTheCallerAsTheLoggedInContact()
    {
        Assert.Equal(91, Build().Input.LoggedInContactId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ineligible_AllowsAnOrdinaryPointToPointJob(bool archived)
    {
        Assert.Null(ReturnJobBuilder.Ineligible(Outbound(o => o with { IsArchived = archived })));
    }

    [Fact]
    public void Ineligible_AllowsABulkImportedJob()
    {
        Assert.Null(ReturnJobBuilder.Ineligible(Outbound()));
    }

    [Fact]
    public void Ineligible_RefusesAVoidJob()
    {
        Assert.NotNull(ReturnJobBuilder.Ineligible(Outbound(o => o with { Void = true })));
    }

    [Fact]
    public void Ineligible_RefusesAJobThatIsItselfAReturn()
    {
        var job = Outbound(o => o with { InformationParentId = 400, OurRef = "Return of E400" });

        Assert.NotNull(ReturnJobBuilder.Ineligible(job));
    }

    [Fact]
    public void Ineligible_AllowsAJobWithAnInformationParentThatIsNotAReturn()
    {
        var job = Outbound(o => o with { InformationParentId = 400, OurRef = "Split of E400" });

        Assert.Null(ReturnJobBuilder.Ineligible(job));
    }

    [Fact]
    public void Ineligible_RefusesChildLegsRoutedJobsAndAgentLegs()
    {
        Assert.NotNull(ReturnJobBuilder.Ineligible(Outbound(o => o with { ParentId = 499 })));
        Assert.NotNull(ReturnJobBuilder.Ineligible(Outbound(o => o with { RouteId = 3 })));
        Assert.NotNull(ReturnJobBuilder.Ineligible(Outbound(o => o with { AgentId = 8 })));
        Assert.NotNull(ReturnJobBuilder.Ineligible(Outbound(o => o with { NationwideLegRole = 2 })));
    }

    [Fact]
    public void BuildLines_CopiesTheOutboundsParcelsLineForLine()
    {
        var items = new[]
        {
            new OutboundItem(3, 1.5, 30, 5, 22, true, null, null, "Satchel A4", false, 0.003m,
                [new OutboundItemType(8, 3)]),
            new OutboundItem(1, 10, 40, 40, 40, null, null, 3, "Box 10kg", null, 0.064m, [])
        };

        var (lines, types) = ReturnJobBuilder.BuildLines(items, 777);

        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(777, l.JobId));
        Assert.Equal([1, 2], lines.Select(l => l.ItemId));
        Assert.Equal([3, 1], lines.Select(l => l.Items));
        Assert.Equal("Satchel A4", lines[0].Notes);
        Assert.Equal(1.5, lines[0].Weight);
        Assert.Equal(40d, lines[1].Length);
        Assert.Equal(3, lines[1].Dgclass);
        Assert.All(lines, l => Assert.Null(l.Barcode));
        Assert.All(lines, l => Assert.Equal((byte)JobItemStatus.Active, l.ItemStatus));
        var type = Assert.Single(types);
        Assert.Equal((777, 1, 8, 3), (type.JobId, type.ItemId, type.ItemTypeId, type.Quantity));
    }

    [Fact]
    public void SummariseParcels_GroupsByNameAndSumsQuantities()
    {
        var items = new[]
        {
            new OutboundItem(3, 1, null, null, null, null, null, null, "Satchel A4", null, null, []),
            new OutboundItem(1, 10, null, null, null, null, null, null, "Box 10kg", null, null, []),
            new OutboundItem(2, 1, null, null, null, null, null, null, "satchel a4", null, null, [])
        };

        Assert.Equal("5 x Satchel A4, 1 x Box 10kg", ReturnJobBuilder.SummariseParcels(items));
        Assert.Equal("1 x Parcel", ReturnJobBuilder.SummariseParcels([new OutboundItem(1, 1, null, null, null, null, null, null, null, null, null, [])]));
        Assert.Equal("No parcels recorded", ReturnJobBuilder.SummariseParcels([]));
    }

    [Fact]
    public void TheResidentialFlagOfTheOldDestinationIsNotCarriedToTheNewOne()
    {
        var draft = Build(Outbound(o => o with {PrivateRes = true}));
        var (lines, _) = ReturnJobBuilder.BuildLines([new OutboundItem(1, 1, null, null, null, null, null, null, "Box", true, null, [])], 9);

        Assert.Null(draft.Input.PrivateRes);
        Assert.Null(lines.Single().PrivateRes);
    }

    [Fact]
    public void AClearedReferenceIsNotReplacedByTheOutboundsOne()
    {
        var draft = Build(request: new ReturnJobRequest {RefA = "  "});

        Assert.Null(draft.Input.Reference);
        Assert.Equal("PO-9", draft.Input.ReferenceB);
    }
}
