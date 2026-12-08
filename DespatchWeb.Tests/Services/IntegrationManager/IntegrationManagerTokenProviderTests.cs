using System.Net;
using System.Text;
using DespatchWeb.Services.IntegrationManager;
using Microsoft.Extensions.Options;

namespace DespatchWeb.Tests.Services.IntegrationManager;

public sealed class IntegrationManagerTokenProviderTests : IDisposable
{
    private const string BaseUrl = "https://integrationmanager.acme.deliverdifferent.com";
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"im-token-{Guid.NewGuid():N}");
    private readonly StubHandler _handler = new();
    private readonly FakeTime _time = new();

    public IntegrationManagerTokenProviderTests() => File.WriteAllText(_path, "assertion-1\n");

    public void Dispose() => File.Delete(_path);

    private IntegrationManagerTokenProvider Sut(string? path = null) =>
        new(new HttpClient(_handler), Options.Create(new IntegrationManagerOptions {AssertionPath = path ?? _path}), _time);

    private static ExchangeContext Context(int tenant = 7, string? user = "u-1") =>
        new(tenant, user, 42, "New Zealand Standard Time", "jo@example.com");

    [Fact]
    public async Task PostsTheExchange_WithTheUsersDetails()
    {
        var token = await Sut().GetTokenAsync(BaseUrl, Context(), CancellationToken.None);

        Assert.Equal("t-1", token);
        var request = Assert.Single(_handler.Requests);
        Assert.Equal($"{BaseUrl}/api/v1/auth/service-token", request.Uri);
        Assert.Equal(
        [
            "grant_type=urn:ietf:params:oauth:grant-type:token-exchange",
            "subject_token=assertion-1",
            "subject_token_type=urn:ietf:params:oauth:token-type:jwt",
            "audience=integrationmanager",
            "tenant_id=7",
            "client_id=42",
            "time_zone=New Zealand Standard Time",
            "user_name=jo@example.com",
            "user_id=u-1"
        ], request.Form);
    }

    [Fact]
    public async Task TheExchange_CarriesTheHeaderIntegrationManagersCsrfCheckRequires()
    {
        await Sut().GetTokenAsync(BaseUrl, Context(), CancellationToken.None);

        Assert.Equal("XMLHttpRequest", Assert.Single(_handler.Requests).RequestedWith);
    }

    [Fact]
    public async Task ReusesAToken_ForTheSameTenantAndUser_ButNeverAcrossEither()
    {
        var sut = Sut();

        var first = await sut.GetTokenAsync(BaseUrl, Context(), CancellationToken.None);
        var again = await sut.GetTokenAsync(BaseUrl, Context(), CancellationToken.None);
        var otherUser = await sut.GetTokenAsync(BaseUrl, Context(user: "u-2"), CancellationToken.None);
        var otherTenant = await sut.GetTokenAsync(BaseUrl, Context(tenant: 8), CancellationToken.None);

        Assert.Equal(first, again);
        Assert.NotEqual(first, otherUser);
        Assert.NotEqual(first, otherTenant);
        Assert.Equal(3, _handler.Requests.Count);
    }

    [Fact]
    public async Task AsksAgainOnceTheTokenIsDueForRefresh()
    {
        var sut = Sut();

        await sut.GetTokenAsync(BaseUrl, Context(), CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(600));
        await sut.GetTokenAsync(BaseUrl, Context(), CancellationToken.None);

        Assert.Equal(2, _handler.Requests.Count);
    }

    [Fact]
    public async Task AMissingAssertionFile_IsNotConfigured_AndYieldsNoToken()
    {
        var sut = Sut(_path + ".missing");

        Assert.False(sut.IsConfigured);
        Assert.Null(await sut.GetTokenAsync(BaseUrl, Context(), CancellationToken.None));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task ARefusedExchange_YieldsNoToken_AndIsNotCached()
    {
        var sut = Sut();
        _handler.Responder = () => new HttpResponseMessage(HttpStatusCode.Forbidden);

        Assert.Null(await sut.GetTokenAsync(BaseUrl, Context(), CancellationToken.None));

        _handler.Responder = () => _handler.Token("t-ok");
        Assert.Equal("t-ok", await sut.GetTokenAsync(BaseUrl, Context(), CancellationToken.None));
    }

    [Fact]
    public async Task ATenantThatIsNotPositive_IsNeverSent()
    {
        Assert.Null(await Sut().GetTokenAsync(BaseUrl, Context(tenant: 0), CancellationToken.None));
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task OnlyTheDetailsGiven_AreSent()
    {
        await Sut().GetTokenAsync(BaseUrl, new ExchangeContext(7, null, null, null, null), CancellationToken.None);

        Assert.Equal(
        [
            "grant_type=urn:ietf:params:oauth:grant-type:token-exchange",
            "subject_token=assertion-1",
            "subject_token_type=urn:ietf:params:oauth:token-type:jwt",
            "audience=integrationmanager",
            "tenant_id=7"
        ], Assert.Single(_handler.Requests).Form);
    }

    private sealed record Captured(string Uri, string[] Form, string? RequestedWith);

    private sealed class StubHandler : HttpMessageHandler
    {
        private int _n;
        public List<Captured> Requests { get; } = [];
        public Func<HttpResponseMessage> Responder { get; set; }

        public StubHandler() => Responder = () => Token($"t-{++_n}");

        public HttpResponseMessage Token(string token) => new(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"access_token":"{{token}}","token_type":"Bearer","expires_in":600}""", Encoding.UTF8,
                "application/json")
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Captured(request.RequestUri!.ToString(),
                body.Length == 0 ? [] : body.Split('&').Select(p => Uri.UnescapeDataString(p.Replace('+', ' '))).ToArray(),
                request.Headers.TryGetValues("X-Requested-With", out var values) ? values.Single() : null));
            return Responder();
        }
    }

    private sealed class FakeTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
