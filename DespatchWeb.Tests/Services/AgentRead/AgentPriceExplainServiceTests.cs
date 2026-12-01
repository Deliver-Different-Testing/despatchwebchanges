using System.Globalization;
using System.Text.Json.Nodes;
using DespatchWeb.Interfaces;
using DespatchWeb.Models;
using DespatchWeb.Models.Accessorial;
using DespatchWeb.Models.Dto;
using DespatchWeb.Services.AgentRead;
using NSubstitute;

namespace DespatchWeb.Tests.Services.AgentRead;

// Parity with the arithmetic findings of dfrntmcp prototype-ts/proposed/price_explain (price_explain.test.ts). The prototype's HTTP
// stubs become repository substitutes; the journey tags become price history audit rows.
public class AgentPriceExplainServiceTests
{
    private static readonly JsonObject Fixture = AgentFixture.Load("price_explain");
    private static readonly Dictionary<string, int> Ids = new() { ["P1042OTG"] = 701201, ["E835V"] = 167522, ["KT1314V"] = 415901 };

    private readonly IJobQueryRepository _jobs = Substitute.For<IJobQueryRepository>();
    private readonly IAccessorialChargeService _accessorials = Substitute.For<IAccessorialChargeService>();
    private readonly INoteRepository _notes = Substitute.For<INoteRepository>();
    private readonly ITenantInfoService _tenant = Substitute.For<ITenantInfoService>();
    private readonly AgentPriceExplainService _service;
    private bool _accessorialsFail;

    public AgentPriceExplainServiceTests()
    {
        _service = new AgentPriceExplainService(_jobs, _accessorials, _notes, _tenant);
        _tenant.ConvertUtcToTenantTimeZone(Arg.Any<DateTime>()).Returns(ci => new DateTimeOffset(ci.Arg<DateTime>(), TimeSpan.Zero));
        _tenant.IsUsTenant().Returns(true);

        _jobs.GetJobIdByNumberAsync(default!).ReturnsForAnyArgs(ci => Ids.TryGetValue(ci.Arg<string>(), out var id) ? id : null);
        _jobs.PodSearchDownloadAsync(default!, default!, default!, default!, default, default, default!, default).ReturnsForAnyArgs(ci =>
        {
            var key = ci.ArgAt<int>(7).ToString(CultureInfo.InvariantCulture);
            var csv = (string?)Fixture["searchCsv"]![key];
            return Task.FromResult<IReadOnlyList<JobDownloadModel>>(csv is null ? [] : AgentFixture.Jobs(csv));
        });
        _jobs.GetPriceDetailReportAsync(default!, default).ReturnsForAnyArgs(ci => Task.FromResult(Raw(ci.Arg<DespatchWeb.Models.RequestModels.PriceDetailReportRequest>().JobId!.Value)));
        _jobs.GetJobWithoutMarkingReadAsync(default).ReturnsForAnyArgs(ci => Task.FromResult(Detail(ci.ArgAt<int>(0))!));
        _accessorials.GetAppliedChargesAsync(default).ReturnsForAnyArgs(ci => _accessorialsFail
            ? Task.FromException<IReadOnlyList<JobAccessorialChargeDto>>(new InvalidOperationException("boom"))
            : Task.FromResult<IReadOnlyList<JobAccessorialChargeDto>>(Charges(ci.ArgAt<int>(0))));
        _notes.GetNotesByJobIdAsync(default).ReturnsForAnyArgs(ci => Task.FromResult<IReadOnlyList<TucNoteViewModel>>(Notes(ci.ArgAt<int>(0))));
    }

    private static JsonNode JobFixture(int id) => Fixture["jobs"]![id.ToString(CultureInfo.InvariantCulture)]!;

    private static IEnumerable<JsonNode?> AsItems(JsonNode? n) => n switch { JsonArray a => a, null => [], _ => [n] };

    private static DateTime Utc(string s) => DateTimeOffset.Parse(s, CultureInfo.InvariantCulture).UtcDateTime;

    private static PriceDetailReportRaw Raw(int id)
    {
        var download = AgentFixture.Jobs((string)Fixture["searchCsv"]![id.ToString(CultureInfo.InvariantCulture)]!)[0];
        var detail = JobFixture(id)["detail"]!["job"]!;
        var lines = (JobFixture(id)["breakdown"] as JsonArray) ?? new JsonArray();
        var bookedAt = download.BookDate;
        List<PricingChangeRow> history = [];

        // An archived job's audit trail is not evidence, so none of its rows come back.
        if (!download.IsArchived)
        {
            history.Add(new PricingChangeRow
            {
                JobId = id, ChangeType = "JobCreated", FieldName = "CreatedBySp", NewValue = id == 701201 ? "uspPrebookSetJobs" : "DD_stpJobRate",
                AtUtc = bookedAt, UpdatedByType = "System"
            });
            history.AddRange(lines.Select(l => new PricingChangeRow
            {
                JobId = id, ChangeType = "Insert", FieldName = "PricingBreakdown", OldValue = null,
                NewValue = $"{(string)l!["name"]!}: ${((decimal)l["amount"]!).ToString("F2", CultureInfo.InvariantCulture)}",
                AtUtc = bookedAt.AddSeconds(2), UpdatedByType = "System"
            }));
        }

        return new PriceDetailReportRaw
        {
            Headers =
            [
                new PriceDetailHeaderRow
                {
                    JobId = id, JobNo = download.JobNumber, ClientName = download.CustomerName, Service = download.Speed ?? "",
                    HeaderAmount = download.Amount, HeaderFuel = download.Fuel, RatedManually = id == 701201,
                    Weight = download.Weight, Cubic = (double?)download.Cubic, Qty = download.Quantity
                }
            ],
            CurrentLines =
            [
                .. lines.Select(l => new PriceDetailLineRow
                {
                    JobId = id, ChargeName = (string)l!["name"]!, ChargeAmount = (decimal)l["amount"]!, CourierPay = (decimal?)l["costAmount"]
                })
            ],
            History = history
        };
    }

    private static JobViewModel Detail(int id)
    {
        var j = JobFixture(id)["detail"]!["job"]!;
        DateTime? Dt(string k) => j[k] is { } v && DateTime.TryParse((string)v, CultureInfo.InvariantCulture, out var d) ? d : null;
        return new JobViewModel
        {
            Id = id, JobNo = (string?)j["jobNo"], StatusName = (string?)j["statusName"], Void = (bool?)j["void"] ?? false,
            IsInvoiced = (bool?)j["isInvoiced"] ?? false,
            CalculateDimsOncePerJob = (bool?)j["calculateDimsOncePerJob"] ?? false,
            TailLiftPu = (bool?)j["tailLiftPu"] ?? false, TailLiftDo = (bool?)j["tailLiftDo"] ?? false,
            Items = (int?)j["items"] ?? 0,
            PickupArrivalTime = Dt("pickupArrivalTime"), PuTime = Dt("puTime"), DeliveryArrivalTime = Dt("deliveryArrivalTime"), CompletedTime = Dt("completedTime"),
            ParcelDimensions =
            [
                .. (j["parcelDimensions"]?.AsArray() ?? []).Select(p => new ParcelDimensions
                {
                    Height = (double?)p!["height"], Length = (double?)p["length"], Depth = (double?)p["depth"], Weight = (double?)p["weight"]
                })
            ]
        };
    }

    private static JobAccessorialChargeDto[] Charges(int id) =>
    [
        .. AsItems(JobFixture(id)["accessorials"]).Where(c => c is not null).Select(c => new JobAccessorialChargeDto
        {
            JobAccessorialChargeId = (int)c!["jobAccessorialChargeId"]!, JobId = id, Name = (string)c["name"]!, ChargeType = (string)c["chargeType"]!,
            BaseRate = (decimal?)c["baseRate"], ItemCount = (int)c["itemCount"]!, CalculatedAmount = (decimal?)c["calculatedAmount"],
            AddedAtStage = (string?)c["addedAtStage"], CreatedBy = (string?)c["createdBy"], AlwaysApply = (bool?)c["alwaysApply"] ?? false
        })
    ];

    private static TucNoteViewModel[] Notes(int id) =>
        [.. (JobFixture(id)["notes"] as JsonArray ?? []).Select(n => new TucNoteViewModel { NoteId = (int)n!["noteId"]!, JobId = id, NoteText = (string)n["note"]! })];

    private static string[] Of(JsonNode? array) => [.. array!.AsArray().Select(x => (string)x!)];
    private static string[] Flags(JsonObject o) => Of(o["priceFlags"]);
    private static string[] Warnings(JsonObject o) => Of(o["warnings"]);

    [Fact]
    public async Task P1042OTG_PhantomFuel_ReportsTheGap_TheObservedRatio_AndSuppressesTheDeltas()
    {
        var o = await _service.GetAsync("P1042OTG", null, null, TestContext.Current.CancellationToken);

        var money = o["money"]!;
        Assert.Equal(309.06m, (decimal)money["amount"]!);
        Assert.Equal(61.81m, (decimal)money["fuel"]!);
        Assert.Equal(247.25m, (decimal)money["rawBaseAmount"]!);
        Assert.Equal(247.25m, (decimal)money["currentLinesTotal"]!);
        Assert.Equal(61.81m, (decimal)money["headerVsLinesGap"]!);
        Assert.Equal(1.25m, (decimal)money["observedFuelRatio"]!);
        Assert.Contains("FUEL-INCLUSIVE", (string)money["explanation"]!);

        var phantom = Assert.Single(Flags(o), f => f.Contains("NO fuel line", StringComparison.Ordinal));
        Assert.Contains("x1.2500", phantom);
        Assert.Contains("+25%", phantom);
        Assert.Contains("RawBaseAmount $247.25", phantom);

        Assert.True((bool)o["job"]!["handPriced"]!);
        Assert.Equal("nightlySp", (string?)o["asBookedCharges"]!["source"]);
        Assert.Null(o["bookedVsCurrentCharges"]);
        Assert.Contains(Warnings(o), w => w.Contains("SUPPRESSED", StringComparison.Ordinal));
        Assert.Contains(Flags(o), f => f.Contains("Hand-priced job", StringComparison.Ordinal));

        Assert.Equal("uninvoiced", (string?)o["job"]!["invoiceState"]);
        Assert.Contains(Flags(o), f => f.Contains("batch nobody has run yet", StringComparison.Ordinal));
    }

    [Fact]
    public async Task E835V_Archived_RatedManuallyIsNullNotFalse_ZeroInvoiceIsNotANumber_AndTheLiftGatePrecedenceFlagFires()
    {
        var o = await _service.GetAsync(null, 167522, null, TestContext.Current.CancellationToken);

        Assert.True((bool)o["job"]!["isArchived"]!);
        Assert.Null(o["job"]!["ratedManually"]);
        Assert.Contains(Warnings(o), w => w.Contains("UNKNOWN on an archived job", StringComparison.Ordinal));
        Assert.Equal("zero", (string?)o["job"]!["invoiceState"]);
        Assert.Contains(Flags(o), f => f.Contains("literal 0", StringComparison.Ordinal));
        Assert.Contains(Flags(o), f => f.Contains("structurally unrecoverable", StringComparison.Ordinal));

        var lift = Assert.Single(Flags(o), f => f.Contains("Lift Gate Delivery", StringComparison.Ordinal));
        Assert.Contains("operator-precedence bug, not a rate", lift);
        var accessorial = o["accessorialCharges"]!.AsArray()[0]!;
        Assert.Equal("booking", (string?)accessorial["addedAtStage"]);
        Assert.Equal("WEBSITE", (string?)accessorial["createdBy"]);

        Assert.Equal(0m, (decimal)o["money"]!["headerVsLinesGap"]!);
        Assert.DoesNotContain(Flags(o), f => f.Contains("does not equal the sum", StringComparison.Ordinal));
        Assert.Equal("unrecoverable", (string?)o["asBookedCharges"]!["source"]);
    }

    [Fact]
    public async Task KT1314V_PerJobMultiply_OnSiteIsNotBillable_AndTheMarsNoteIsExpected()
    {
        var o = await _service.GetAsync("KT1314V", null, null, TestContext.Current.CancellationToken);

        Assert.Equal(655.79m, (decimal)o["money"]!["amount"]!);
        Assert.Equal(0m, (decimal)o["money"]!["headerVsLinesGap"]!);
        Assert.Equal("Mileage", (string?)o["chargeLines"]!["rateBasis"]!["now"]);
        Assert.Equal("low", (string?)o["chargeLines"]!["rateBasis"]!["confidence"]);
        Assert.Equal("invoiced", (string?)o["job"]!["invoiceState"]);
        Assert.Equal(419002, (int?)o["job"]!["invoiceNumber"]);

        Assert.Contains(Flags(o), f => f.Contains("exactly 4x $53.00", StringComparison.Ordinal));

        Assert.Equal(46, (int?)o["onSite"]!["pickupMinutes"]);
        Assert.True((bool)o["onSite"]!["pickupOver15"]!);
        Assert.Null(o["onSite"]!["deliveryMinutes"]);
        Assert.Equal(0, (int)o["onSite"]!["waitLinesOnJob"]!);
        Assert.Contains("ON SITE, not billable", (string)o["onSite"]!["meaning"]!);
        Assert.Contains(Flags(o), f => f.Contains("46 minutes on site at pickup and no wait line", StringComparison.Ordinal));

        Assert.DoesNotContain(Flags(o), f => f.Contains("precedence bug", StringComparison.Ordinal));
        Assert.Contains(Flags(o), f => f.Contains("MARS", StringComparison.Ordinal));

        var deltas = o["bookedVsCurrentCharges"]!.AsArray();
        Assert.Equal(5, deltas.Count);
        Assert.All(deltas, d => Assert.Equal(0m, (decimal)d!["delta"]!));
    }

    [Fact]
    public async Task TheLiveRecalculationPreview_IsOmittedWithAReason_AndNeverCalled()
    {
        var o = await _service.GetAsync("KT1314V", null, "full", TestContext.Current.CancellationToken);

        var omitted = Assert.Single(o["omitted"]!.AsArray())!;
        Assert.Equal("wouldPriceNow", (string?)omitted["part"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)omitted["because"]));
        Assert.Null(o["wouldPriceNow"]);
    }

    [Fact]
    public async Task TheDepth_DecidesWhichReadsAreMade()
    {
        var money = await _service.GetAsync("KT1314V", null, "money", TestContext.Current.CancellationToken);
        Assert.Null(money["chargeLines"]);
        Assert.Null(money["onSite"]);
        Assert.Null(money["asBookedCharges"]);
        await _accessorials.DidNotReceiveWithAnyArgs().GetAppliedChargesAsync(default);
        await _jobs.DidNotReceiveWithAnyArgs().GetJobWithoutMarkingReadAsync(default);

        var lines = await _service.GetAsync("KT1314V", null, "lines", TestContext.Current.CancellationToken);
        Assert.NotNull(lines["chargeLines"]);
        Assert.NotNull(lines["accessorialCharges"]);
        Assert.Null(lines["asBookedCharges"]);
        Assert.Null(lines["omitted"]);
    }

    [Fact]
    public async Task AnInvalidDepth_IsRejected_AndAnUnknownJobIsNotFound()
    {
        await Assert.ThrowsAsync<AgentReadException>(() => _service.GetAsync("KT1314V", null, "rates", TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<AgentReadException>(() => _service.GetAsync(null, null, null, TestContext.Current.CancellationToken));

        var missing = await _service.GetAsync("NOPE", null, null, TestContext.Current.CancellationToken);
        Assert.False((bool)missing["found"]!);
    }

    [Fact]
    public async Task AnUnreadablePart_IsReportedAsUnknown_NotAsEmpty()
    {
        _accessorialsFail = true;

        var o = await _service.GetAsync("KT1314V", null, null, TestContext.Current.CancellationToken);

        Assert.Contains(Warnings(o), w => w.Contains("applied accessorial charges could not be read", StringComparison.Ordinal) && w.Contains("UNKNOWN", StringComparison.Ordinal));
        Assert.Null(o["accessorialCharges"]);
    }

    [Fact]
    public async Task TheService_NeverCallsAWritingPath()
    {
        await _service.GetAsync("P1042OTG", null, null, TestContext.Current.CancellationToken);

        Assert.DoesNotContain(_jobs.ReceivedCalls(), c => c.GetMethodInfo().Name is not ("GetJobIdByNumberAsync" or "PodSearchDownloadAsync" or "GetPriceDetailReportAsync" or "GetJobWithoutMarkingReadAsync"));
        Assert.DoesNotContain(_accessorials.ReceivedCalls(), c => c.GetMethodInfo().Name != nameof(IAccessorialChargeService.GetAppliedChargesAsync));
        Assert.DoesNotContain(_notes.ReceivedCalls(), c => c.GetMethodInfo().Name != nameof(INoteRepository.GetNotesByJobIdAsync));
    }
}
