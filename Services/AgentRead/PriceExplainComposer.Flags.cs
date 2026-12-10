#nullable enable
using System.Globalization;
using System.Text.RegularExpressions;
using DespatchWeb.Reporting;

namespace DespatchWeb.Services.AgentRead;

public static partial class PriceExplainComposer
{
    [GeneratedRegex(@"lift ?gate|liftgate", RegexOptions.IgnoreCase)]
    private static partial Regex LiftGate();

    [GeneratedRegex("delivery", RegexOptions.IgnoreCase)]
    private static partial Regex DeliveryWord();

    /// <summary>Each flag carries the arithmetic that proves it; most severe first.</summary>
    private static List<string> Flags(FlagContext c)
    {
        List<(int Rank, string Text)> flags = [];
        var input = c.Input;
        var header = c.Amount ?? 0m;
        var lines = c.LinesTotal ?? 0m;
        var full = input.Depth == PriceExplainDepth.Full;

        if ((input.Detail?.Void ?? input.Download?.Void ?? c.PriceJob?.Header.Void) == true)
        {
            flags.Add((0, "Void: nothing below is billable. Check all three: the Void flag, a VOIDED row in the change log, and a job with no charge lines at all."));
        }

        if (c.Gap is { } gap && Math.Abs(gap) > Tolerance && lines > 0)
        {
            var hasFuelLine = c.Current.Any(l => PriceLineClassifier.IsFuel(l.PricingBreakdownTypeId, l.ChargeName));
            if (!hasFuelLine && gap > 0)
            {
                var ratio = 1 + gap / lines;
                var pct = Round2(gap / lines * 100).ToString("0.##", CultureInfo.InvariantCulture);
                flags.Add((1,
                    $"Header {Money(header)} is {Money(gap)} above its own charge lines ({Money(lines)}) and there is NO fuel line: that is lines x{ratio.ToString("F4", CultureInfo.InvariantCulture)} (+{pct}%), "
                    + "the recurring-fuel recompute shape. "
                    + $"RawBaseAmount {(c.RawBaseAmount is { } raw ? Money(raw) : "is not readable here")} still holds the contracted rate. "
                    + "The ratio reported is the one OBSERVED, not assumed: fuel is configured per client, so another client shows another number."));
            }
            else
            {
                flags.Add((2, $"Header {Money(header)} does not equal the sum of its charge lines {Money(lines)} (gap {Money(gap)})."));
            }
        }

        if (c.HandPriced)
        {
            flags.Add((3, "Hand-priced job: the lines do NOT have to sum to the amount, it will never re-rate, and nothing here should be used to correct the amount from the lines. Booked-vs-current money deltas are suppressed for exactly that reason."));
        }

        if (c.IsArchived == true)
        {
            flags.Add((4, "Archived: every price edit after completion left NO journey trace and the archive row carries no user column, so WHO repriced this is structurally unrecoverable. 'The history shows no price change' proves nothing here."));
            if (c.PriceJob?.Header.BookingParentId is not null && lines > Math.Max(header, 0m) * 1.5m && lines - header > 1m)
            {
                flags.Add((1,
                    $"Split leg on an archived job: the archived breakdown has no child job column, so these lines ({Money(lines)}) are the PARENT's whole breakdown shown against this leg's own header ({Money(header)}). Attribution is lost: this is not a gap to chase."));
            }
        }

        AddFindings(flags, c, full);
        AddLiftGate(flags, c);
        AddPerItemDimensions(flags, c);
        AddOnSite(flags, c);

        var state = input.Download is null ? null : InvoiceState(input.Download.InvoiceNumber);
        var isVoid = (input.Detail?.Void ?? input.Download?.Void ?? c.PriceJob?.Header.Void) == true;
        if (state == "zero")
        {
            flags.Add((2, "InvoiceNumber is the literal 0: that is not an invoice number. Counting 0 as invoiced is a recorded trap."));
        }

        if (state == "uninvoiced" && !isVoid)
        {
            flags.Add((4, "No invoice number: almost always a batch nobody has run yet, not money going missing."));
        }

        if (c.Amount == 0m)
        {
            flags.Add((1, "Amount is $0.00: a ZIP in no zone, or a manual price never entered."));
        }

        if (input.PriceNotRecalculatedNote == true)
        {
            flags.Add((5, "A 'Price not recalculated - no rate found' note is present. That is the MARS guard and is EXPECTED where a driver confirmed weight or item count: it does not mean the price is wrong."));
        }

        return [.. flags.OrderBy(f => f.Rank).Select(f => f.Text)];
    }

    // Reuses the app's own finding engine for double charges, deleted lines and a changed rate basis; its header-fuel finding is
    // not used because it hardcodes the 25% ratio. Booked-line findings need the history, and a hand-priced job has none to compare.
    private static void AddFindings(List<(int Rank, string Text)> flags, FlagContext c, bool full)
    {
        foreach (var finding in c.Input.Findings)
        {
            switch (finding.Type)
            {
                case "Possible double-charge":
                    flags.Add((1, finding.Detail + " Possible double charge."));
                    break;
                case "Deleted line" when full && !c.HandPriced:
                    flags.Add((2, finding.Detail));
                    break;
                case "Rate basis changed" when full && !c.HandPriced:
                    flags.Add((2, finding.Detail + " (label only: verify by amount, never by label)."));
                    break;
            }
        }
    }

    // On the booking page `&&` binds tighter than `||`, so a lift-gate delivery accessorial is auto-ticked on every quote.
    private static void AddLiftGate(List<(int Rank, string Text)> flags, FlagContext c)
    {
        if (c.Input.Detail is not { } detail || c.Input.Accessorials is null) return;

        foreach (var a in c.Input.Accessorials)
        {
            var name = a.Name ?? string.Empty;
            if (!LiftGate().IsMatch(name) || !DeliveryWord().IsMatch(name)) continue;
            if (!string.Equals(a.AddedAtStage, "booking", StringComparison.OrdinalIgnoreCase) || detail.TailLiftDo) continue;

            var amount = a.OverrideAmount ?? a.CalculatedAmount;
            flags.Add((1,
                $"\"{name}\"{(amount is { } v ? $" ({Money(v)})" : "")} was auto-ticked at BOOKING with no tail lift requested (tailLiftDo is false): "
                + "that is the booking page's operator-precedence bug, not a rate. The operator can untick it, so the symptom is a quote quietly too expensive, not a silent under-bill."));
        }
    }

    // The most common price bug: per-job dimensions are stored pre-divided and rating multiplies them back up by the item count.
    private static void AddPerItemDimensions(List<(int Rank, string Text)> flags, FlagContext c)
    {
        var quantity = c.Input.Detail?.Quantity ?? c.PriceJob?.Header.Qty;
        if (c.Input.Detail is not { CalculateDimsOncePerJob: true } || quantity is not > 1) return;

        var weightTotal = Round2(c.Current.Where(l => PriceLineClassifier.Classify(l.ChargeName) == PriceLineClassifier.Bucket.Weight).Sum(l => l.ChargeAmount));
        if (weightTotal <= 0) return;

        var per = Round2(weightTotal / quantity.Value);
        if (Math.Abs(per * quantity.Value - weightTotal) >= 0.005m) return;

        flags.Add((1,
            $"Weight charge {Money(weightTotal)} is exactly {quantity}x {Money(per)} (the item count) while dimensions are recorded PER JOB (calculateDimsOncePerJob = true). "
            + "Booking stores per-job consignments PRE-DIVIDED and rating multiplies them back up; nothing validates the pairing, so data from an external caller, a bulk edit or an import overcharges. "
            + "This is the per-item/per-job multiply: check the recorded weight against quantity x per-item weight before you conclude anything."));
    }

    private static void AddOnSite(List<(int Rank, string Text)> flags, FlagContext c)
    {
        if (c.OnSite is not { } onSite || onSite.WaitLines > 0) return;

        foreach (var (end, minutes) in new[] { ("pickup", onSite.PickupMinutes), ("delivery", onSite.DeliveryMinutes) })
        {
            if (minutes is not > OnSiteQualifyingMinutes) continue;
            flags.Add((3,
                $"{minutes} minutes on site at {end} and no wait line. Recorded is NOT billed: dispatcher-entered arrival times are display only by documented decision, "
                + "and only the driver's Job Not Ready event bills, in allowance multiples. The usual answer to 'why is there no wait charge' is that the driver never pressed the button, not that a rate is wrong."));
        }
    }
}
