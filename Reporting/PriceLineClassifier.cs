using System.Globalization;
using System.Text.RegularExpressions;

namespace DespatchWeb.Reporting;

// Classifies pricing charge lines into audit buckets, and parses distance from distance-line names.
// Fuel is decided by the line's PricingBreakdownType when it has one (see Classify / IsFuel); the other buckets are
// still read from the name on purpose: the type list has no Congestion / Tolls types yet, and
// PricingBreakdown.IsAccessorial is a dead flag (0 on every engine line - confirmed on DFRNT 671/671).
// Never read RawBaseAmount here (it lumps accessorials into base - audit invariant #3).
public static partial class PriceLineClassifier
{
    public enum Bucket
    {
        BaseDistance,
        Fuel,
        Weight,
        Cubic,
        Congestion,
        AfterHours,
        WaitTime,
        Tolls,
        HazmatDg,
        Surcharge,
        Other
    }

    // The 9 accessorial buckets, in Job Detail column order.
    public static readonly Bucket[] AccessorialBuckets =
    [
        Bucket.Weight, Bucket.Cubic, Bucket.Congestion, Bucket.AfterHours,
        Bucket.WaitTime, Bucket.Tolls, Bucket.HazmatDg, Bucket.Surcharge, Bucket.Other
    ];

    public static bool IsAccessorial(Bucket b) => Array.IndexOf(AccessorialBuckets, b) >= 0;

    /// <summary>
    /// Whether a line is fuel. The line's type decides when it has one (<c>PricingBreakdownType.IsFuel</c>); only a line
    /// with no type yet (archive lines before the M6 backfill, or any line written by an old writer) is read by name.
    /// </summary>
    public static bool IsFuel(int? pricingBreakdownTypeId, string chargeName) =>
        pricingBreakdownTypeId is { } typeId
            ? Helpers.PricingBreakdownTypes.IsFuelType(typeId)
            : Classify(chargeName) == Bucket.Fuel;

    /// <summary>
    /// The bucket for a current line. Fuel is decided by the line's type when it has one (a typed line that is not a
    /// fuel type is never Fuel, whatever its name says); every other bucket, and any line with no type yet, is read
    /// from the name, as before.
    /// </summary>
    public static Bucket Classify(int? pricingBreakdownTypeId, string chargeName)
    {
        if (pricingBreakdownTypeId is not { } typeId)
        {
            return Classify(chargeName);
        }

        return Helpers.PricingBreakdownTypes.IsFuelType(typeId) ? Bucket.Fuel : ClassifyNonFuel(chargeName);
    }

    public static Bucket Classify(string chargeName)
    {
        var n = (chargeName ?? string.Empty).Trim().ToLowerInvariant();

        // Fuel is always a separate " Fuel"-suffixed row - bucket to Fuel regardless of parent.
        return n.Contains("fuel") ? Bucket.Fuel : ClassifyNonFuel(chargeName);
    }

    private static Bucket ClassifyNonFuel(string chargeName)
    {
        var n = (chargeName ?? string.Empty).Trim().ToLowerInvariant();

        if (n.StartsWith("base") || n.StartsWith("distance"))
        {
            return Bucket.BaseDistance;
        }

        // Flight / agent / recovery legs carry their own base-like miles - keep them out of
        // BaseDistance to avoid double-counting.
        if (n.StartsWith("pickup (") || n.StartsWith("delivery (") || n.Contains("flight"))
        {
            return Bucket.Other;
        }

        if (n.Contains("weight"))
        {
            return Bucket.Weight;
        }

        if (n.Contains("cubic") || n == "cube")
        {
            return Bucket.Cubic;
        }

        if (n.Contains("congestion"))
        {
            return Bucket.Congestion;
        }

        if (n.Contains("after hours") || n.StartsWith("after"))
        {
            return Bucket.AfterHours;
        }

        if (n.Contains("wait"))
        {
            return Bucket.WaitTime;
        }

        if (n.Contains("toll"))
        {
            return Bucket.Tolls;
        }

        if (n.Contains("dangerous goods") || n.Contains("hazmat") || n == "dg")
        {
            return Bucket.HazmatDg;
        }

        return n.Contains("surcharge")
            ? Bucket.Surcharge
            : Bucket.Other;
    }

    // Parses miles from a distance-line name.
    //   "Distance (20 mi incl., 65 mi charged)" -> (included: 20, charged: 65)
    //   "Distance (69 mi charged)"              -> (included: 0,  charged: 69)
    //   "Base (108 miles)" / "Pickup (12 miles)"-> (included: 0,  charged: 108)
    //   NZ and AU lines say km ("Distance (20 km incl., 65 km charged)") and parse the same; the number is the line's own unit.
    // Returns null when the name carries no mileage.
    public static (decimal Included, decimal Charged)? ParseMiles(string chargeName)
    {
        if (string.IsNullOrWhiteSpace(chargeName))
        {
            return null;
        }

        var incl = IncRegex().Match(chargeName);
        var chg = ChgRegex().Match(chargeName);
        if (incl.Success || chg.Success)
        {
            return (ParseDec(incl.Groups[1].Value), ParseDec(chg.Groups[1].Value));
        }

        var plain = PlainRegex().Match(chargeName);
        if (plain.Success)
        {
            return (0m, ParseDec(plain.Groups[1].Value));
        }

        return null;
    }

    // System distance parsed from a job's current lines (first distance line found).
    public static decimal? SystemMilesFromLines(IEnumerable<string> chargeNames)
    {
        foreach (var name in chargeNames)
        {
            var m = ParseMiles(name);
            if (m is { } v)
            {
                return v.Included + v.Charged;
            }
        }

        return null;
    }

    private static decimal ParseDec(string s) =>
        decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0m;

    [GeneratedRegex(@"([\d.]+)\s*(?:mi(?:les)?|km)\s*incl", RegexOptions.IgnoreCase, "en-NZ")]
    private static partial Regex IncRegex();

    [GeneratedRegex(@"([\d.]+)\s*(?:mi(?:les)?|km)\s*charged", RegexOptions.IgnoreCase, "en-NZ")]
    private static partial Regex ChgRegex();

    [GeneratedRegex(@"\(([\d.]+)\s*(?:mi(?:les)?|km)\)", RegexOptions.IgnoreCase, "en-NZ")]
    private static partial Regex PlainRegex();
}