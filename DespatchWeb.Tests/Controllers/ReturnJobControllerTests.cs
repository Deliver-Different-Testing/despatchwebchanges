using DespatchWeb.Controllers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Returns;
using DespatchWeb.Services;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DespatchWeb.Tests.Controllers;

public class ReturnJobControllerTests
{
    private readonly IReturnJobService _service = Substitute.For<IReturnJobService>();
    private readonly IAccessKeyService _keys = Substitute.For<IAccessKeyService>();
    private readonly ITenantInfoService _info = Substitute.For<ITenantInfoService>();

    private ReturnJobController Sut() => new(_service, _keys, _info);

    [Fact]
    public async Task Return_Is403AndBooksNothingWithoutTheBookReturnAction()
    {
        _keys.HasAsync("dw-book-return").Returns(false);

        var result = await Sut().Return(5, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(403, Assert.IsType<ObjectResult>(result).StatusCode);
        await _service.DidNotReceiveWithAnyArgs().BookReturnAsync(default, default!, default);
    }

    [Fact]
    public async Task Return_ReturnsTheNewJobWhenBooked()
    {
        _keys.HasAsync("dw-book-return").Returns(true);
        _service.BookReturnAsync(5, Arg.Any<ReturnJobRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReturnJobResult(true, 9, "E9", 42m, false, null));

        var result = await Sut().Return(5, null, TestContext.Current.CancellationToken);

        var ok = Assert.IsType<OkObjectResult>(result);
        Assert.Contains("E9", System.Text.Json.JsonSerializer.Serialize(ok.Value));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(409)]
    public async Task Return_PassesTheServicesRefusalStatusThrough(int status)
    {
        _keys.HasAsync("dw-book-return").Returns(true);
        _service.BookReturnAsync(5, Arg.Any<ReturnJobRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReturnJobResult(false, null, null, null, false, "no", status));

        var result = await Sut().Return(5, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(status, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Return_Is500WhenTheServiceThrows()
    {
        _keys.HasAsync("dw-book-return").Returns(true);
        _service.BookReturnAsync(5, Arg.Any<ReturnJobRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        var result = await Sut().Return(5, new ReturnJobRequest(), TestContext.Current.CancellationToken);

        Assert.Equal(500, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task Draft_Is403WithoutTheActionAndOtherwise404ForAnUnseenJob()
    {
        _keys.HasAsync("dw-book-return").Returns(false);
        Assert.Equal(403, Assert.IsType<ObjectResult>(await Sut().Draft(5, TestContext.Current.CancellationToken)).StatusCode);

        _keys.HasAsync("dw-book-return").Returns(true);
        _service.GetDraftAsync(5, Arg.Any<CancellationToken>()).Returns((ReturnJobDraftView?)null);
        Assert.IsType<NotFoundObjectResult>(await Sut().Draft(5, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Draft_ReturnsTheDraftWhenVisible()
    {
        _keys.HasAsync("dw-book-return").Returns(true);
        var view = new ReturnJobDraftView(5, "E5", 1, "Acme", 2, "Pat", new DespatchWeb.Models.AddressViewModel(),
            new DespatchWeb.Models.AddressViewModel(), 4, 2, "1 x Box", null, null, null, null, null);
        _service.GetDraftAsync(5, Arg.Any<CancellationToken>()).Returns(view);

        var result = await Sut().Draft(5, TestContext.Current.CancellationToken);

        Assert.Same(view, Assert.IsType<OkObjectResult>(result).Value);
    }
}
