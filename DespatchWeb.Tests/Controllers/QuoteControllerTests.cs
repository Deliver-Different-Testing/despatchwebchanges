using DespatchWeb.Controllers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Quotes;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DespatchWeb.Tests.Controllers;

[TestSubject(typeof(QuoteController))]
public class QuoteControllerTests
{
    private readonly IQuoteService _service = Substitute.For<IQuoteService>();
    private readonly ITenantInfoService _tenantInfo = Substitute.For<ITenantInfoService>();
    private readonly DespatchWeb.Services.Quotes.IBookingQuoteClient _booking = Substitute.For<DespatchWeb.Services.Quotes.IBookingQuoteClient>();

    private QuoteController Staff()
    {
        _tenantInfo.GetClientTypeId().Returns(4);
        return new QuoteController(_service, _tenantInfo, _booking);
    }

    private QuoteController NotStaff(int? clientTypeId)
    {
        _tenantInfo.GetClientTypeId().Returns(clientTypeId);
        return new QuoteController(_service, _tenantInfo, _booking);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(null)]
    public async Task EveryAction_IsStaffOnly_AndTouchesNothingForAnyoneElse(int? clientTypeId)
    {
        var controller = NotStaff(clientTypeId);

        Assert.IsType<ForbidResult>(await controller.List(new QuoteListRequest(), CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.Get(1, CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.Accept(new QuoteAcceptRequest { JobId = 1 }, CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.Void(new QuoteJobRequest { JobId = 1 }, CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.Unvoid(new QuoteJobRequest { JobId = 1 }, CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.AddressCompleted(new QuoteAddressCheckRequest { JobId = 1 }, CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.Email(new QuoteEmailRequest { JobId = 1, To = ["a@b.co"] }, CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.AddCustomCharge(new QuoteCustomChargeRequest { JobId = 1, Description = "x", Amount = 5 }, CancellationToken.None));
        Assert.IsType<ForbidResult>(await controller.RemoveCustomCharge(new QuoteRemoveChargeRequest { JobId = 1, PricingBreakdownId = 2 }, CancellationToken.None));
        await _service.DidNotReceiveWithAnyArgs().ListAsync(default!, default);
        await _service.DidNotReceiveWithAnyArgs().AcceptAsync(default!, default);
        await _service.DidNotReceiveWithAnyArgs().VoidAsync(default, default);
        await _service.DidNotReceiveWithAnyArgs().UnvoidAsync(default, default);
        await _service.DidNotReceiveWithAnyArgs().AddCustomChargeAsync(default!, default);
        await _booking.DidNotReceiveWithAnyArgs().EmailAsync(default, default!, default, default);
        await _service.DidNotReceiveWithAnyArgs().RemoveCustomChargeAsync(default!, default);
    }

    [Fact]
    public async Task List_ReturnsTheQuotes()
    {
        var rows = new List<QuoteRowModel> { new() { JobId = 5, JobNumber = "UC-5" } };
        _service.ListAsync(Arg.Any<QuoteListRequest>(), Arg.Any<CancellationToken>()).Returns(rows);

        var result = await Staff().List(new QuoteListRequest { ShowExpired = true }, CancellationToken.None);

        Assert.Same(rows, Assert.IsType<OkObjectResult>(result).Value);
    }

    [Fact]
    public async Task Get_UnknownQuote_Is404()
    {
        _service.GetAsync(9, Arg.Any<CancellationToken>()).Returns((QuoteDetailModel?)null);

        Assert.IsType<NotFoundResult>(await Staff().Get(9, CancellationToken.None));
    }

    [Fact]
    public async Task Accept_Success_IsOk_AndARefusalIsABadRequestWithTheReason()
    {
        var request = new QuoteAcceptRequest { JobId = 5, OrderNumber = "PO-1", ReadyNow = true };
        _service.AcceptAsync(request, Arg.Any<CancellationToken>()).Returns(new QuoteResult { Success = true, JobId = 5 });
        Assert.IsType<OkObjectResult>(await Staff().Accept(request, CancellationToken.None));

        _service.AcceptAsync(request, Arg.Any<CancellationToken>()).Returns(new QuoteResult { Success = false, Message = "This quote has expired." });
        var refused = Assert.IsType<BadRequestObjectResult>(await Staff().Accept(request, CancellationToken.None));
        Assert.Equal("This quote has expired.", Assert.IsType<QuoteResult>(refused.Value).Message);
    }

    [Fact]
    public async Task VoidAndUnvoid_PassTheJobAndMapRefusals()
    {
        _service.VoidAsync(5, Arg.Any<CancellationToken>()).Returns(new QuoteResult { Success = true, JobId = 5 });
        _service.UnvoidAsync(5, Arg.Any<CancellationToken>()).Returns(new QuoteResult { Success = false, Message = "This quote is not voided." });

        Assert.IsType<OkObjectResult>(await Staff().Void(new QuoteJobRequest { JobId = 5 }, CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(await Staff().Unvoid(new QuoteJobRequest { JobId = 5 }, CancellationToken.None));
    }

    [Fact]
    public async Task CustomCharges_PassTheRequest_AndMapRefusals()
    {
        var add = new QuoteCustomChargeRequest { JobId = 5, Description = "Third man", Amount = 200 };
        _service.AddCustomChargeAsync(add, Arg.Any<CancellationToken>()).Returns(new QuoteResult { Success = true, JobId = 5 });
        var remove = new QuoteRemoveChargeRequest { JobId = 5, PricingBreakdownId = 9 };
        _service.RemoveCustomChargeAsync(remove, Arg.Any<CancellationToken>()).Returns(new QuoteResult { Success = false, Message = "Custom charge not found on this job." });

        Assert.IsType<OkObjectResult>(await Staff().AddCustomCharge(add, CancellationToken.None));
        Assert.IsType<BadRequestObjectResult>(await Staff().RemoveCustomCharge(remove, CancellationToken.None));
    }

    [Fact]
    public async Task AddressCompleted_ReportsTheOutcome_AndARefusalIsABadRequest()
    {
        var request = new QuoteAddressCheckRequest { JobId = 5 };
        _service.CheckAddressAsync(request, Arg.Any<CancellationToken>()).Returns(new QuoteAddressCheckResult { Success = true, Outcome = "PriceStands", PickupMiles = 3.2m, ToleranceMiles = 15 });
        var ok = Assert.IsType<OkObjectResult>(await Staff().AddressCompleted(request, CancellationToken.None));
        Assert.Equal("PriceStands", Assert.IsType<QuoteAddressCheckResult>(ok.Value).Outcome);

        _service.CheckAddressAsync(request, Arg.Any<CancellationToken>()).Returns(new QuoteAddressCheckResult { Success = false, Message = "A stop has no map position yet." });
        Assert.IsType<BadRequestObjectResult>(await Staff().AddressCompleted(request, CancellationToken.None));
    }

    [Fact]
    public async Task Email_NeedsAnAddress_AndHandsTheCallersCookieToBooking()
    {
        var controller = Staff();
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        controller.HttpContext.Request.Headers.Cookie = "c=1";
        _booking.EmailAsync(5, Arg.Any<IReadOnlyList<string>>(), "c=1", Arg.Any<CancellationToken>()).Returns(new QuoteResult { Success = true, JobId = 5 });

        Assert.IsType<BadRequestObjectResult>(await controller.Email(new QuoteEmailRequest { JobId = 5, To = [" "] }, CancellationToken.None));
        Assert.IsType<OkObjectResult>(await controller.Email(new QuoteEmailRequest { JobId = 5, To = ["ruth@acme.example"] }, CancellationToken.None));
        await _booking.Received(1).EmailAsync(5, Arg.Is<IReadOnlyList<string>>(l => l.Single() == "ruth@acme.example"), "c=1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AServiceFailure_Is500()
    {
        _service.ListAsync(Arg.Any<QuoteListRequest>(), Arg.Any<CancellationToken>()).ThrowsAsync(new Exception("Database error"));

        var result = await Staff().List(new QuoteListRequest(), CancellationToken.None);

        Assert.Equal(500, Assert.IsType<ObjectResult>(result).StatusCode);
    }
}
