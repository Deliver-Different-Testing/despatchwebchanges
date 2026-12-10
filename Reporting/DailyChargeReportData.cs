#nullable enable
using System.Globalization;

namespace DespatchWeb.Reporting;

public enum DailyChargeColumn
{
    ExtraStop,
    StopMiles,
    WaitTime,
    AfterHours,
    WeekendHoliday,
    Lodging,
    Tolls,
    Congestion,
    HoldAndShip,
    ExtraAirwayBill,
    Other
}

public sealed record DailyChargeRow(
    string JobNo,
    string Reference,
    string RatingBasis,
    decimal? BillableMiles,
    decimal Base,
    decimal Fuel,
    IReadOnlyDictionary<DailyChargeColumn, decimal> Charges,
    decimal Total);

public sealed class DailyChargeReportData
{
    public const string DefaultReferenceHeading = "Reference";

    public string ClientName { get; private init; } = string.Empty;
    public string ReferenceHeading { get; private init; } = DefaultReferenceHeading;
    public DateTime FromDate { get; private init; }
    public DateTime ToDate { get; private init; }
    public IReadOnlyList<DailyChargeRow> Rows { get; private init; } = [];
    public IReadOnlyList<DailyChargeColumn> Columns { get; private init; } = [];
    public IReadOnlyList<PriceChangeLogEntry> ChangeLog { get; private init; } = [];
    public CultureInfo Culture { get; private init; } = CultureInfo.InvariantCulture;

    public decimal TotalBase => Rows.Sum(r => r.Base);
    public decimal TotalFuel => Rows.Sum(r => r.Fuel);
    public decimal TotalOf(DailyChargeColumn c) => Rows.Sum(r => r.Charges.GetValueOrDefault(c));
    public decimal GrandTotal => Rows.Sum(r => r.Total);

    public static string Heading(DailyChargeColumn c) => c switch
    {
        DailyChargeColumn.ExtraStop => "Extra stop",
        DailyChargeColumn.StopMiles => "Stop miles",
        DailyChargeColumn.WaitTime => "Wait time",
        DailyChargeColumn.AfterHours => "After-hours",
        DailyChargeColumn.WeekendHoliday => "Weekend / holiday",
        DailyChargeColumn.Lodging => "Lodging",
        DailyChargeColumn.Tolls => "Tolls",
        DailyChargeColumn.Congestion => "Congestion",
        DailyChargeColumn.HoldAndShip => "Hold and ship",
        DailyChargeColumn.ExtraAirwayBill => "Extra airway bill",
        _ => "Other"
    };

    public static DailyChargeColumn Classify(string chargeName)
    {
        var n = (chargeName ?? string.Empty).Trim().ToLowerInvariant();
        if (n.Contains("stop") && n.Contains("mile")) return DailyChargeColumn.StopMiles;
        if (SharedColumn(n) is { } shared) return shared;
        if (n.Contains("stop")) return DailyChargeColumn.ExtraStop;
        if (n.Contains("lodging")) return DailyChargeColumn.Lodging;
        if (n.Contains("weekend") || n.Contains("holiday")) return DailyChargeColumn.WeekendHoliday;
        if (n.Contains("hold") && n.Contains("ship")) return DailyChargeColumn.HoldAndShip;
        if (n.Contains("airway") || n.Contains("air waybill") || n.Contains("awb")) return DailyChargeColumn.ExtraAirwayBill;

        return SharedColumn(n) ?? DailyChargeColumn.Other;
    }

    private static DailyChargeColumn? SharedColumn(string lowerName) => PriceLineClassifier.Classify(lowerName) switch
    {
        PriceLineClassifier.Bucket.WaitTime => DailyChargeColumn.WaitTime,
        PriceLineClassifier.Bucket.AfterHours => DailyChargeColumn.AfterHours,
        PriceLineClassifier.Bucket.Tolls => DailyChargeColumn.Tolls,
        PriceLineClassifier.Bucket.Congestion => DailyChargeColumn.Congestion,
        _ => null
    };

    private static bool CanBeZoneLane(string chargeName) => PriceLineClassifier.Classify(chargeName) is not (
        PriceLineClassifier.Bucket.Weight or PriceLineClassifier.Bucket.Cubic
        or PriceLineClassifier.Bucket.HazmatDg or PriceLineClassifier.Bucket.Surcharge);

    public static DailyChargeReportData From(
        PriceDetailReportData source, string clientName, string? referenceHeading, DateTime from, DateTime to,
        int? clientId = null)
    {
        var jobs = source.Jobs.Where(j => !j.Header.Void && (clientId is null || j.Header.ClientId == clientId)).OrderBy(j => j.Header.JobNo, StringComparer.Ordinal).ToList();
        var rows = jobs.Select(ToRow).ToList();

        var used = Enum.GetValues<DailyChargeColumn>()
            .Where(c => rows.Any(r => r.Charges.GetValueOrDefault(c) != 0m))
            .ToList();

        var jobNos = jobs.Select(j => j.Header.JobNo).ToHashSet();
        return new DailyChargeReportData
        {
            ClientName = clientName,
            ReferenceHeading = string.IsNullOrWhiteSpace(referenceHeading) ? DefaultReferenceHeading : referenceHeading.Trim(),
            FromDate = from,
            ToDate = to,
            Rows = rows,
            Columns = used,
            ChangeLog = source.ChangeLog.Where(e => jobNos.Contains(e.JobNo)).ToList(),
            Culture = source.Culture
        };
    }

    private static DailyChargeRow ToRow(PriceDetailJob job)
    {
        var charges = new Dictionary<DailyChargeColumn, decimal>();
        decimal baseAmount = 0m;
        decimal fuel = 0m;
        string? zoneLane = null;
        var hasMiles = job.Current.Any(l =>
            PriceLineClassifier.ParseMiles(l.ChargeName) is not null && Classify(l.ChargeName) != DailyChargeColumn.StopMiles);

        foreach (var line in job.Current)
        {
            switch (PriceLineClassifier.Classify(line.PricingBreakdownTypeId, line.ChargeName))
            {
                case PriceLineClassifier.Bucket.Fuel:
                    fuel += line.ChargeAmount;
                    continue;
                case PriceLineClassifier.Bucket.BaseDistance:
                    baseAmount += line.ChargeAmount;
                    continue;
            }

            var column = Classify(line.ChargeName);
            if (!hasMiles && zoneLane is null && column == DailyChargeColumn.Other && CanBeZoneLane(line.ChargeName))
            {
                zoneLane = line.ChargeName;
                baseAmount += line.ChargeAmount;
                continue;
            }

            charges[column] = charges.GetValueOrDefault(column) + line.ChargeAmount;
        }

        return new DailyChargeRow(
            job.Header.JobNo,
            job.Header.Reference,
            hasMiles ? "Mileage" : zoneLane ?? job.RateBasis(false),
            job.SystemMiles ?? job.Header.TotalDistance,
            baseAmount,
            fuel,
            charges,
            job.CurrentLinesTotal);
    }
}
