using DeliverDifferentReporting.Services;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using DespatchWeb.Models.RequestModels;
using DespatchWeb.Services;
using Microsoft.AspNetCore.Http;
using NSubstitute;

namespace DespatchWeb.Tests.Reporting;

public class PriceReportServiceDailyChargeTests
{
    private readonly IJobQueryRepository _repo = Substitute.For<IJobQueryRepository>();

    private PriceReportService Sut() => new(
        Substitute.For<IHttpContextAccessor>(),
        Substitute.For<ITenantBrandingService>(),
        Substitute.For<ITenantInfoService>(),
        _repo);

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task DailyCharge_needs_exactly_one_client(int clientCount)
    {
        var request = new PriceDetailReportRequest { ClientIds = [.. Enumerable.Range(1, clientCount)] };

        await Assert.ThrowsAsync<ArgumentException>(() => Sut().GenerateDailyChargeReportAsync(request));

        await _repo.DidNotReceiveWithAnyArgs().GetPriceDetailReportAsync(default, default);
    }

    [Fact]
    public async Task DailyCharge_rejects_an_unknown_client()
    {
        _repo.GetDailyChargeClientAsync(9, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(string ClientName, string ReferenceHeading)?>(null));
        var request = new PriceDetailReportRequest { ClientIds = [9] };

        await Assert.ThrowsAsync<ArgumentException>(() => Sut().GenerateDailyChargeReportAsync(request));
    }
}
