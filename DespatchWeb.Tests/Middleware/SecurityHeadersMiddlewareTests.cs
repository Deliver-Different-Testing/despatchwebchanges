using System.Net;
using System.Text;
using DespatchWeb.Middleware;
using DespatchWeb.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DespatchWeb.Tests.Middleware;

[Collection(SerilogGlobalLoggerCollection.Name)]
public class SecurityHeadersMiddlewareTests
{
    private static IHost CreateHost(bool enforceNonce = false, string environment = "Production", int cspPermitsPerMinute = CspReportEndpoint.DefaultPermitsPerMinute) =>
        new HostBuilder()
            .UseEnvironment(environment)
            .ConfigureWebHost(web =>
            {
                web.UseTestServer();
                web.ConfigureServices(s =>
                {
                    s.AddRouting();
                    s.AddSingleton<IOptions<CspOptions>>(Options.Create(new CspOptions { EnforceNonce = enforceNonce }));
                });
                web.Configure(app =>
                {
                    app.UseCsrfProtection();
                    app.UseSecurityHeaders();
                    app.UseRouting();
                    app.UseEndpoints(e =>
                    {
                        e.MapGet("/ok", (HttpContext c) => c.Items[CspNonce.ItemKey]?.ToString());
                        e.MapCspReportEndpoint(cspPermitsPerMinute);
                    });
                });
            })
            .Start();

    private static string Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var v) ? string.Join(";", v) : string.Empty;

    private static string NonceIn(string policy)
    {
        var start = policy.IndexOf("'nonce-", StringComparison.Ordinal) + "'nonce-".Length;
        return policy[start..policy.IndexOf('\'', start)];
    }

    [Fact]
    public async Task Default_KeepsEnforcedLegacyCsp_AndAddsNonceReportOnly()
    {
        using var host = CreateHost();
        var response = await host.GetTestClient().GetAsync("/ok", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        var enforced = Header(response, "Content-Security-Policy");
        var reportOnly = Header(response, "Content-Security-Policy-Report-Only");

        Assert.Contains("'unsafe-eval'", enforced);
        Assert.DoesNotContain("'nonce-", enforced);
        Assert.Equal(body, NonceIn(reportOnly));
        Assert.Contains("'strict-dynamic'", reportOnly);
        Assert.Contains("object-src 'none'", reportOnly);
        Assert.Contains("base-uri 'none'", reportOnly);
        Assert.DoesNotContain("'unsafe-eval'", reportOnly);
        Assert.DoesNotMatch(@"script-src[^;]*'unsafe-inline'", reportOnly);
        Assert.Contains("style-src 'self' 'unsafe-inline'", reportOnly);
        Assert.DoesNotMatch(@"img-src[^;]*\shttps:(\s|;|$)", reportOnly);
        Assert.Contains("https://img.icons8.com", reportOnly);
        Assert.Contains("report-uri /api/csp-report", reportOnly);
        Assert.Contains("report-to csp-endpoint", reportOnly);
        Assert.Contains("csp-endpoint=\"/api/csp-report\"", Header(response, "Reporting-Endpoints"));
    }

    [Fact]
    public async Task Nonce_IsFreshPerRequest_AndLongEnough()
    {
        using var host = CreateHost();
        var client = host.GetTestClient();
        var a = await client.GetStringAsync("/ok", TestContext.Current.CancellationToken);
        var b = await client.GetStringAsync("/ok", TestContext.Current.CancellationToken);

        Assert.NotEqual(a, b);
        Assert.True(Convert.FromBase64String(a).Length >= 16);
    }

    [Fact]
    public async Task EnforceFlag_MakesNonceCspTheEnforcedPolicy_WithoutUnsafeScriptSources()
    {
        using var host = CreateHost(enforceNonce: true);
        var response = await host.GetTestClient().GetAsync("/ok", TestContext.Current.CancellationToken);

        var enforced = Header(response, "Content-Security-Policy");
        Assert.Contains("'nonce-", enforced);
        Assert.Contains("'strict-dynamic'", enforced);
        Assert.DoesNotContain("'unsafe-eval'", enforced);
        Assert.DoesNotMatch(@"script-src[^;]*'unsafe-inline'", enforced);
        Assert.Contains("upgrade-insecure-requests", enforced);
        Assert.Equal(string.Empty, Header(response, "Content-Security-Policy-Report-Only"));
    }

    [Fact]
    public async Task Development_OmitsUpgradeInsecureRequests()
    {
        using var host = CreateHost(environment: "Development");
        var response = await host.GetTestClient().GetAsync("/ok", TestContext.Current.CancellationToken);

        Assert.DoesNotContain("upgrade-insecure-requests", Header(response, "Content-Security-Policy-Report-Only"));
    }

    [Theory]
    [InlineData("application/csp-report", "{\"csp-report\":{\"violated-directive\":\"script-src-elem\",\"blocked-uri\":\"https://evil.example/x.js?token=secret\",\"document-uri\":\"https://acme.despatch.example.com/jobs/123?email=a@b.com\",\"disposition\":\"report\"}}")]
    [InlineData("application/reports+json", "[{\"type\":\"csp-violation\",\"body\":{\"effectiveDirective\":\"script-src-elem\",\"blockedURL\":\"https://evil.example/x.js?token=secret\",\"documentURL\":\"https://acme.despatch.example.com/jobs/123?email=a@b.com\",\"disposition\":\"report\"}}]")]
    public async Task CspReport_IsAcceptedWithoutCsrfHeader_AndAnonymous(string contentType, string json)
    {
        using var host = CreateHost();
        var response = await host.GetTestClient().PostAsync("/api/csp-report",
            new StringContent(json, Encoding.UTF8, contentType), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task CspReport_OversizedBody_IsRejected()
    {
        using var host = CreateHost();
        var response = await host.GetTestClient().PostAsync("/api/csp-report",
            new StringContent(new string('a', 20_000), Encoding.UTF8, "application/csp-report"),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task CspReport_LogsAtMostFiveViolationsPerRequest()
    {
        using var logs = new LogCapture();
        using var host = CreateHost();
        var item = "{\"type\":\"csp-violation\",\"body\":{\"effectiveDirective\":\"script-src-elem\"}}";
        var json = "[" + string.Join(",", Enumerable.Repeat(item, 12)) + "]";

        var response = await host.GetTestClient().PostAsync("/api/csp-report",
            new StringContent(json, Encoding.UTF8, "application/reports+json"), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(5, logs.Events.Count(e => e.RenderMessage().Contains("CSP violation")));
    }

    [Fact]
    public async Task CspReport_IsRateLimitedPerClient()
    {
        using var host = CreateHost(cspPermitsPerMinute: 2);
        var client = host.GetTestClient();
        var ct = TestContext.Current.CancellationToken;
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            var response = await client.PostAsync("/api/csp-report",
                new StringContent("{}", Encoding.UTF8, "application/csp-report"), ct);
            codes.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.TooManyRequests], codes);
    }

    [Fact]
    public void Summary_ReplacesControlCharacters_InLoggedFields()
    {
        var summary = CspViolationSummary.Parse(
            "{\"csp-report\":{\"violated-directive\":\"script-src\\r\\nINJECTED fake line\",\"disposition\":\"re\\tport\",\"document-uri\":\"https://a.example/p%0D%0Aq\"}}");

        var all = string.Concat(summary[0].Directive, summary[0].Disposition, summary[0].DocumentPath, summary[0].BlockedOrigin, summary[0].SourceOrigin);
        Assert.DoesNotContain(all, char.IsControl);
        Assert.StartsWith("script-src", summary[0].Directive);
    }

    [Fact]
    public void Summary_ReplacesUnicodeLineAndParagraphSeparators()
    {
        var summary = CspViolationSummary.Parse(
            "{\"csp-report\":{\"violated-directive\":\"script-src\\u2028INJECTED\\u2029fake\\u0085x\"}}");

        Assert.Equal("script-src INJECTED fake x", summary[0].Directive);
    }

    [Fact]
    public void Summary_OriginOmitsUserInfo_AndKeepsNonDefaultPort()
    {
        var summary = CspViolationSummary.Parse(
            "{\"csp-report\":{\"violated-directive\":\"img-src\",\"blocked-uri\":\"https://user:pass@evil.example:8443/x.png\",\"source-file\":\"https://tok@cdn.example/a.js\"}}");

        Assert.Equal("https://evil.example:8443", summary[0].BlockedOrigin);
        Assert.Equal("https://cdn.example", summary[0].SourceOrigin);
        Assert.DoesNotContain("pass", summary[0].ToString());
        Assert.DoesNotContain("tok@", summary[0].ToString());
    }

    [Fact]
    public void Summary_StripsQueryAndPath_FromUrls()
    {
        var summary = CspViolationSummary.Parse(
            "{\"csp-report\":{\"violated-directive\":\"script-src-elem\",\"blocked-uri\":\"https://evil.example/x.js?token=secret\",\"document-uri\":\"https://acme.despatch.example.com/jobs/123?email=a@b.com\",\"source-file\":\"https://cdn.example.com/a.js\"}}");

        Assert.Single(summary);
        Assert.Equal("script-src-elem", summary[0].Directive);
        Assert.Equal("https://evil.example", summary[0].BlockedOrigin);
        Assert.Equal("/jobs/123", summary[0].DocumentPath);
        Assert.Equal("https://cdn.example.com", summary[0].SourceOrigin);
        Assert.DoesNotContain("secret", summary[0].ToString());
        Assert.DoesNotContain("a@b.com", summary[0].ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void Summary_MalformedInput_YieldsNothing(string json) =>
        Assert.Empty(CspViolationSummary.Parse(json));

    [Fact]
    public void EnforceNonce_DefaultsOff()
    {
        Assert.False(new CspOptions().EnforceNonce);
    }

    [Fact]
    public void ShippedAppSettings_DeclareEnforcementOff()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "appsettings.json"));
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));

        var flag = doc.RootElement.GetProperty("Security").GetProperty("Csp").GetProperty("EnforceNonce");
        Assert.Equal(System.Text.Json.JsonValueKind.False, flag.ValueKind);
    }
}
