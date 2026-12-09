#nullable enable
using System.Globalization;
using System.Text.Json.Nodes;
using DespatchWeb.Models;
using DespatchWeb.Models.Accessorial;
using DespatchWeb.Models.Dto;
using DespatchWeb.Reporting;

namespace DespatchWeb.Services.AgentRead;

public static partial class PriceExplainComposer
{
    private sealed record OnSiteResult(JsonObject Json, int? PickupMinutes, int? DeliveryMinutes, int WaitLines);

    private sealed record FlagContext(
        PriceExplainInput Input,
        PriceDetailJob? PriceJob,
        decimal? Amount,
        decimal? LinesTotal,
        decimal? Gap,
        bool HandPriced,
        bool? IsArchived,
        decimal? RawBaseAmount,
        OnSiteResult? OnSite,
        IReadOnlyList<PriceDetailLineRow> Current,
        BookedMethod Method);

    private static string BucketName(PriceLineClassifier.Bucket bucket)
    {
        var name = bucket.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    private static string InvoiceState(int? invoiceNumber) => invoiceNumber switch
    {
        null => "uninvoiced",
        0 => "zero",
        _ => "invoiced"
    };

    private static JsonObject JobBlock(
        PriceExplainInput input, PriceDetailHeaderRow? header, bool? ratedManually, bool handPriced, IReadOnlyList<PriceDetailLineRow> current, bool lines)
    {
        var download = input.Download;
        var detail = input.Detail;
        var job = new JsonObject
        {
            ["id"] = input.JobId,
            ["number"] = NullIfEmpty(header?.JobNo) ?? NullIfEmpty(download?.JobNumber) ?? NullIfEmpty(detail?.JobNo),
            ["client"] = NullIfEmpty(detail?.Client ?? detail?.ClientName) ?? NullIfEmpty(header?.ClientName) ?? NullIfEmpty(download?.CustomerName),
            ["service"] = NullIfEmpty(header?.Service) ?? NullIfEmpty(download?.Speed),
            ["status"] = NullIfEmpty(download?.StatusName) ?? NullIfEmpty(detail?.StatusName),
            ["void"] = detail?.Void ?? download?.Void ?? header?.Void,
            ["isArchived"] = download?.IsArchived,
            ["ratedManually"] = ratedManually,
            ["handPriced"] = handPriced || input.Depth == PriceExplainDepth.Full ? handPriced : null,
            ["isInvoiced"] = detail?.IsInvoiced,
            ["invoiceNumber"] = download?.InvoiceNumber is > 0 ? download.InvoiceNumber : null,
            ["invoiceState"] = download is null ? null : InvoiceState(download.InvoiceNumber),
            ["booked"] = download is null || download.BookDate == default ? null : Stamp(download.BookDate),
            ["pickedUp"] = Stamp(download?.PickedUpDate ?? detail?.PuTime),
            ["delivered"] = Stamp(download?.DeliveredDate ?? detail?.CompletedTime)
        };

        if (!lines) return job;

        var parcels = detail?.ParcelDimensions ?? [];
        job["weight"] = detail?.Weight ?? header?.Weight ?? download?.Weight;
        job["quantity"] = detail?.Quantity ?? header?.Qty ?? download?.Quantity;
        job["items"] = detail?.Items;
        job["cubic"] = header?.Cubic ?? (double?)download?.Cubic;
        job["dims"] = new JsonArray([.. parcels.Select(p => (JsonNode)new JsonObject
        {
            ["items"] = 1, ["l"] = p.Length, ["w"] = p.Depth, ["h"] = p.Height, ["weight"] = p.Weight
        })]);
        job["parcelWeightSum"] = parcels.Count > 0 ? Math.Round(parcels.Sum(p => p.Weight ?? 0), 2) : null;
        job["roadMiles"] = detail?.Distance;
        job["systemMiles"] = PriceLineClassifier.SystemMilesFromLines(current.Select(l => l.ChargeName));
        job["perJobDimensions"] = detail?.CalculateDimsOncePerJob;
        job["tailLiftPickup"] = detail?.TailLiftPu;
        job["tailLiftDelivery"] = detail?.TailLiftDo;
        job["accessorialChargeGroupId"] = detail?.AccessorialChargeGroupId;
        job["pickupAddress"] = Address(detail?.PickupAddress) ?? NullIfEmpty(header?.PickupAddress);
        job["deliveryAddress"] = Address(detail?.DeliveryAddress) ?? NullIfEmpty(header?.DeliveryAddress);
        return job;
    }

    private static string? Address(AddressViewModel? a) => a is null
        ? null
        : JobSearchComposer.Address(a.AddressLine1, a.AddressLine2, a.AddressLine3, a.AddressLine4, a.AddressLine5, a.AddressLine6, a.AddressLine7, a.AddressLine8);

    private static JsonObject MoneyBlock(
        JobDownloadModel? download, PriceDetailHeaderRow? header, decimal? amount, decimal? linesTotal, decimal? gap,
        IReadOnlyList<PriceDetailLineRow> current, PriceExplainDepth depth)
    {
        var hasFuelLine = current.Any(l => PriceLineClassifier.IsFuel(l.PricingBreakdownTypeId, l.ChargeName));
        decimal? observedRatio = gap is { } g && g > Tolerance && linesTotal is > 0 && amount is { } a && !hasFuelLine
            ? Math.Round(a / linesTotal.Value, 4, MidpointRounding.AwayFromZero)
            : null;
        var driverLines = current.Where(l => l.CourierPay is not null).Sum(l => l.CourierPay!.Value);

        return new JsonObject
        {
            ["amount"] = amount,
            ["fuel"] = download?.Fuel ?? header?.HeaderFuel,
            ["ppd"] = download?.Ppd,
            ["rawBaseAmount"] = download?.RawBaseAmount,
            ["currentLinesTotal"] = linesTotal,
            ["headerVsLinesGap"] = gap,
            ["observedFuelRatio"] = observedRatio,
            ["driverPay"] = new JsonObject
            {
                ["payment"] = download?.CourierPayment,
                ["fuel"] = download?.CourierFuel,
                ["bonus"] = download?.CourierBonus,
                ["linesTotal"] = depth >= PriceExplainDepth.Lines ? driverLines : null
            },
            ["explanation"] = "amount is FUEL-INCLUSIVE: fuel is a COMPONENT of it, never an addend. Summing them manufactures money that does not exist."
        };
    }

    private static (string Basis, string Confidence, string? Why) RateBasisOf(IReadOnlyList<string> names)
    {
        var basis = names.Any(n => PriceLineClassifier.ParseMiles(n) is not null) ? "Mileage" : "Zone (flat)";
        var legShaped = names.Where(n =>
        {
            var l = n.Trim().ToLowerInvariant();
            return l.StartsWith("pickup (", StringComparison.Ordinal) || l.StartsWith("delivery (", StringComparison.Ordinal) || l.Contains("flight", StringComparison.Ordinal);
        }).ToList();

        return legShaped.Count == 0
            ? (basis, "high", null)
            : (basis, "low", $"leg-shaped line(s) present ({string.Join(", ", legShaped.Take(3))}): on door-to-door work the engine labels every leg with literal road miles whichever method priced it, so the label carries no information about the rating method");
    }

    private static JsonObject ChargeLinesBlock(PriceDetailJob priceJob, IReadOnlyList<PriceDetailLineRow> current)
    {
        var buckets = Enum.GetValues<PriceLineClassifier.Bucket>().ToDictionary(b => b, _ => 0m);
        List<JsonNode> rows = [];
        foreach (var line in current)
        {
            var bucket = PriceLineClassifier.Classify(line.PricingBreakdownTypeId, line.ChargeName);
            buckets[bucket] += line.ChargeAmount;
            var miles = PriceLineClassifier.ParseMiles(line.ChargeName);
            rows.Add(new JsonObject
            {
                ["name"] = line.ChargeName,
                ["amount"] = line.ChargeAmount,
                ["driverPay"] = line.CourierPay,
                ["bucket"] = BucketName(bucket),
                ["miles"] = miles is { } m ? new JsonObject { ["included"] = m.Included, ["charged"] = m.Charged } : null,
                ["childJobId"] = line.ChildJobId
            });
        }

        var basis = RateBasisOf([.. current.Select(l => l.ChargeName)]);
        var bucketJson = new JsonObject();
        foreach (var (bucket, total) in buckets) bucketJson[BucketName(bucket)] = Round2(total);

        return new JsonObject
        {
            ["current"] = new JsonArray([.. rows]),
            ["buckets"] = bucketJson,
            ["rateBasis"] = new JsonObject
            {
                ["now"] = priceJob.RateBasis(booked: false),
                ["confidence"] = basis.Confidence,
                ["why"] = basis.Why
            }
        };
    }

    private static JsonArray AccessorialsOf(IReadOnlyList<JobAccessorialChargeDto> charges) =>
        new([.. charges.Select(c => (JsonNode)new JsonObject
        {
            ["name"] = c.Name,
            ["chargeType"] = c.ChargeType,
            ["calculatedAmount"] = c.CalculatedAmount,
            ["overrideAmount"] = c.OverrideAmount,
            ["effectiveAmount"] = c.OverrideAmount ?? c.CalculatedAmount,
            ["addedAtStage"] = c.AddedAtStage,
            ["createdBy"] = c.CreatedBy,
            ["created"] = Stamp(c.Created),
            ["alwaysApply"] = c.AlwaysApply,
            ["appliedByRule"] = c.AppliedByRule,
            ["inputValue"] = c.InputValue,
            ["itemCount"] = c.ItemCount,
            ["freeAllowance"] = c.FreeAllowance,
            ["minimumCharge"] = c.MinimumCharge,
            ["maximumCharge"] = c.MaximumCharge,
            ["notes"] = NullIfEmpty(c.Notes)
        })]);

    private static JsonObject AsBookedBlock(PriceDetailJob? priceJob, string source, BookedMethod method)
    {
        var known = priceJob is not null && method is BookedMethod.InsertBatch or BookedMethod.Rollback;
        return new JsonObject
        {
            ["source"] = source,
            ["method"] = method switch
            {
                BookedMethod.InsertBatch => "insertBatch",
                BookedMethod.Rollback => "rollback",
                _ => null
            },
            ["lines"] = known
                ? new JsonArray([.. priceJob!.Booked.Select(b => (JsonNode)new JsonObject { ["name"] = b.ChargeName, ["amount"] = b.Amount })])
                : null
        };
    }

    private static JsonArray? BookedVsCurrent(
        PriceDetailJob? priceJob, IReadOnlyList<PriceDetailLineRow> current, bool handPriced, BookedMethod method, List<string> warnings)
    {
        if (priceJob is null || method is not (BookedMethod.InsertBatch or BookedMethod.Rollback)) return null;

        if (handPriced)
        {
            warnings.Add("Booked-vs-current deltas are SUPPRESSED: this job is hand-priced, its lines do not have to sum to its amount, and a computed gap would be a fiction.");
            return null;
        }

        var order = new List<string>();
        var names = new Dictionary<string, string>();
        foreach (var name in priceJob.Booked.Select(b => b.ChargeName).Concat(current.Select(c => c.ChargeName)))
        {
            var key = name.Trim().ToLowerInvariant();
            if (names.TryAdd(key, name)) order.Add(key);
        }

        return new JsonArray([.. order.Select(key =>
        {
            var booked = priceJob.Booked.Where(b => b.ChargeName.Trim().ToLowerInvariant() == key).ToList();
            var now = current.Where(c => c.ChargeName.Trim().ToLowerInvariant() == key).ToList();
            var bookedTotal = booked.Sum(b => b.Amount);
            var nowTotal = now.Sum(c => c.ChargeAmount);
            return (JsonNode)new JsonObject
            {
                ["name"] = names[key],
                ["booked"] = booked.Count > 0 ? Round2(bookedTotal) : null,
                ["current"] = now.Count > 0 ? Round2(nowTotal) : null,
                ["delta"] = Round2(nowTotal - bookedTotal)
            };
        })]);
    }

    private static JsonArray ChangeLogBlock(IReadOnlyList<PriceChangeLogEntry> log) =>
        new([.. log.Select(e => (JsonNode)new JsonObject
        {
            ["at"] = e.WhenLocal.DateTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
            ["by"] = e.Who,
            ["field"] = e.Field,
            ["old"] = e.Old,
            ["new"] = e.New
        })]);

    private static OnSiteResult OnSiteOf(JobViewModel detail, IReadOnlyList<PriceDetailLineRow> current)
    {
        var pickup = Minutes(detail.PickupArrivalTime, detail.PuTime);
        var delivery = Minutes(detail.DeliveryArrivalTime, detail.CompletedTime);
        var waitLines = current.Count(l => PriceLineClassifier.Classify(l.ChargeName) == PriceLineClassifier.Bucket.WaitTime);
        var json = new JsonObject
        {
            ["pickupMinutes"] = pickup,
            ["deliveryMinutes"] = delivery,
            ["pickupOver15"] = pickup is null ? null : pickup > OnSiteQualifyingMinutes,
            ["deliveryOver15"] = delivery is null ? null : delivery > OnSiteQualifyingMinutes,
            ["waitLinesOnJob"] = waitLines,
            ["meaning"] = "ON SITE, not billable. Over 15 minutes at either end qualifies and a job can qualify twice: the ends are counted separately, never summed. "
                          + "Only the driver's Support -> Job Not Ready event bills; dispatcher-entered arrival times are display only."
        };
        return new OnSiteResult(json, pickup, delivery, waitLines);
    }

    private static int? Minutes(DateTime? arrive, DateTime? depart)
    {
        if (arrive is null || depart is null) return null;
        var m = (depart.Value - arrive.Value).TotalMinutes;
        return m is >= 0 and <= 600 ? (int)Math.Round(m, MidpointRounding.AwayFromZero) : null;
    }

    private static string Money(decimal v) => "$" + v.ToString("F2", CultureInfo.InvariantCulture);

    private static decimal Round2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static string? Stamp(DateTime? t) => t?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
}
