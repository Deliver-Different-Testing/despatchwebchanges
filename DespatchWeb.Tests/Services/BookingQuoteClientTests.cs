using System.Net;
using System.Text;
using DespatchWeb.Services.Quotes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace DespatchWeb.Tests.Services;

public class BookingQuoteClientTests
{
    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Sent { get; private set; }
        public string? SentBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Sent = request;
            SentBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static BookingQuoteClient Client(StubHandler handler, string? baseUrl = "https://booking.example", bool development = false)
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(development ? Environments.Development : Environments.Production);
        return new BookingQuoteClient(new HttpClient(handler), Options.Create(new BookingApiOptions { BaseUrl = baseUrl }), environment);
    }

    [Fact]
    public async Task Email_PostsToBookingWithTheCallersCookie_AndReportsSuccess()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"success\":true,\"messages\":[],\"expiresUtc\":\"2026-12-21T03:00:00Z\"}");

        var result = await Client(handler).EmailAsync(9001, ["ruth@acme.example"], ".AspNet.SharedCookie=abc", CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(HttpMethod.Post, handler.Sent!.Method);
        Assert.Equal("https://booking.example/API/Quote/9001/Email", handler.Sent.RequestUri!.ToString());
        Assert.Equal(".AspNet.SharedCookie=abc", handler.Sent.Headers.GetValues("Cookie").Single());
        Assert.Contains("ruth@acme.example", handler.SentBody);
        Assert.NotNull(result.ExpiresUtc);
    }

    [Fact]
    public async Task Email_ShowsBookingsOwnReasonWhenItRefuses()
    {
        var handler = new StubHandler(HttpStatusCode.BadRequest, "{\"success\":false,\"messages\":[{\"message\":\"This quote has expired.\"}]}");

        var result = await Client(handler).EmailAsync(9001, ["a@b.co"], "c=1", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("This quote has expired.", result.Message);
    }

    [Fact]
    public async Task Email_A403CarriesBookingsPermissionMessage()
    {
        var handler = new StubHandler(HttpStatusCode.Forbidden, "{\"success\":false,\"messages\":[{\"message\":\"You do not have permission to do that.\"}]}");

        var result = await Client(handler).EmailAsync(1, ["a@b.co"], "c=1", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal("You do not have permission to do that.", result.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task Email_ASignInProblemSaysSoInsteadOfLeakingAnHtmlLoginPage(HttpStatusCode status)
    {
        var result = await Client(new StubHandler(status, "<html>login</html>")).EmailAsync(1, ["a@b.co"], "c=1", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Sign in again", result.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("http://booking.example")]
    public async Task Email_NeedsAnHttpsBookingAddress_AndNeverCallsOut(string? baseUrl)
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"success\":true}");

        var result = await Client(handler, baseUrl).EmailAsync(1, ["a@b.co"], "c=1", CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(handler.Sent);
    }

    [Fact]
    public async Task Email_HttpIsFineInDevelopment() =>
        Assert.True((await Client(new StubHandler(HttpStatusCode.OK, "{\"success\":true}"), "http://localhost:5000", development: true)
            .EmailAsync(1, ["a@b.co"], "c=1", CancellationToken.None)).Success);

    [Fact]
    public async Task Email_WithoutACookieThereIsNothingToForward()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"success\":true}");

        var result = await Client(handler).EmailAsync(1, ["a@b.co"], null, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Null(handler.Sent);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("garbage", false)]
    [InlineData("{\"success\":true}", true)]
    [InlineData("{\"success\":false}", false)]
    public void Parse_ReadsTheSuccessFlag(string body, bool expected) => Assert.Equal(expected, BookingQuoteClient.Parse(body).Success);
}
