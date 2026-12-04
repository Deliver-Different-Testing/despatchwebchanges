using ClosedXML.Excel;
using DeliverDifferentReporting.Models;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using DespatchWeb.Reporting;
using NSubstitute;
using QuestPDF.Infrastructure;

namespace DespatchWeb.Tests.Reporting;

public class DailyChargeReportTests
{
    private const string Reason = "Driver confirmed 92 miles";

    private static readonly DateTime Day = new(2026, 11, 20);

    [Theory]
    [InlineData("Extra stop", DailyChargeColumn.ExtraStop)]
    [InlineData("Stop miles (12 mi)", DailyChargeColumn.StopMiles)]
    [InlineData("Wait Time", DailyChargeColumn.WaitTime)]
    [InlineData("After Hours", DailyChargeColumn.AfterHours)]
    [InlineData("Weekend", DailyChargeColumn.WeekendHoliday)]
    [InlineData("Public holiday", DailyChargeColumn.WeekendHoliday)]
    [InlineData("Lodging", DailyChargeColumn.Lodging)]
    [InlineData("Tolls", DailyChargeColumn.Tolls)]
    [InlineData("Congestion", DailyChargeColumn.Congestion)]
    [InlineData("Hold and ship", DailyChargeColumn.HoldAndShip)]
    [InlineData("Extra airway bill", DailyChargeColumn.ExtraAirwayBill)]
    [InlineData("Dangerous Goods", DailyChargeColumn.Other)]
    [InlineData("Stop wait time", DailyChargeColumn.WaitTime)]
    [InlineData("Stop after hours", DailyChargeColumn.AfterHours)]
    [InlineData("Stop tolls", DailyChargeColumn.Tolls)]
    [InlineData("Stop congestion", DailyChargeColumn.Congestion)]
    [InlineData("Stop miles after hours", DailyChargeColumn.StopMiles)]
    public void Classify_maps_charge_names_to_report_columns(string name, DailyChargeColumn expected)
    {
        Assert.Equal(expected, DailyChargeReportData.Classify(name));
    }

    [Fact]
    public void Mileage_job_splits_into_base_fuel_charges_and_total()
    {
        var data = Build();

        var row = data.Rows.Single(r => r.JobNo == "KT100");
        Assert.Equal("Mileage", row.RatingBasis);
        Assert.Equal(375m, row.BillableMiles);
        Assert.Equal(732.00m, row.Base);
        Assert.Equal(183.00m, row.Fuel);
        Assert.Equal(125.00m, row.Charges[DailyChargeColumn.Lodging]);
        Assert.Equal(25.00m, row.Charges[DailyChargeColumn.AfterHours]);
        Assert.Equal(55.85m, row.Charges[DailyChargeColumn.Tolls]);
        Assert.Equal(1120.85m, row.Total);
        Assert.Equal("HB-1", row.Reference);
    }

    [Fact]
    public void Zone_job_shows_the_lane_name_as_rating_basis_and_lane_amount_as_base()
    {
        var row = Build().Rows.Single(r => r.JobNo == "KT200");

        Assert.Equal("ATL to CLT", row.RatingBasis);
        Assert.Equal(90m, row.Base);
        Assert.Equal(22.5m, row.Fuel);
    }

    [Fact]
    public void Columns_only_include_charges_with_a_value_in_the_period_in_spec_order()
    {
        var data = Build();

        Assert.Equal(
            [DailyChargeColumn.AfterHours, DailyChargeColumn.Lodging, DailyChargeColumn.Tolls],
            data.Columns);
    }

    [Fact]
    public void Void_jobs_are_left_out()
    {
        var data = Build();

        Assert.DoesNotContain(data.Rows, r => r.JobNo == "KT300");
        Assert.DoesNotContain(data.ChangeLog, e => e.JobNo == "KT300");
    }

    [Theory]
    [InlineData(null, "Reference")]
    [InlineData("  ", "Reference")]
    [InlineData("Housebill", "Housebill")]
    public void Reference_heading_defaults_when_the_client_has_none(string heading, string expected)
    {
        Assert.Equal(expected, Build(heading).ReferenceHeading);
    }

    [Fact]
    public void Customer_workbook_has_no_change_log_and_no_reason()
    {
        using var wb = Open(new DailyChargeSpreadsheet(Build("Housebill"), new ReportBranding(), false));

        Assert.Equal(["Daily Charges"], wb.Worksheets.Select(w => w.Name));
        var ws = wb.Worksheet("Daily Charges");
        Assert.Equal("Housebill", ws.Cell(1, 2).GetString());
        Assert.DoesNotContain(ws.CellsUsed(), c => c.GetString().Contains(Reason));
    }

    [Fact]
    public void Internal_workbook_adds_the_change_log_with_the_reason()
    {
        using var wb = Open(new DailyChargeSpreadsheet(Build(), new ReportBranding(), true));

        var log = wb.Worksheet("Change Log");
        Assert.Equal("Reason", log.Cell(1, 7).GetString());
        Assert.Contains(log.CellsUsed(), c => c.GetString() == Reason);
    }

    [Fact]
    public void Workbook_total_row_is_the_sum_of_the_job_rows_in_every_money_column()
    {
        using var wb = Open(new DailyChargeSpreadsheet(Build(), new ReportBranding(), false));
        var ws = wb.Worksheet("Daily Charges");
        var totalRow = ws.LastRowUsed()!.RowNumber();
        var compared = 0;

        for (var col = 2; col <= ws.LastColumnUsed()!.ColumnNumber(); col++)
        {
            var total = ws.Cell(totalRow, col);
            if (total.IsEmpty() || !total.TryGetValue<decimal>(out var expected))
            {
                continue;
            }

            var sum = Enumerable.Range(2, totalRow - 2)
                .Sum(r => ws.Cell(r, col).TryGetValue<decimal>(out var v) ? v : 0m);
            Assert.True(expected == sum, $"Column {ws.Cell(1, col).GetString()}: total {expected} but rows add to {sum}");
            compared++;
        }

        Assert.True(compared >= 3, "Expected base, fuel and total columns to be compared");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Workbook_never_shows_driver_pay_on_the_daily_sheet(bool internalCopy)
    {
        using var wb = Open(new DailyChargeSpreadsheet(Build(), new ReportBranding(), internalCopy));
        var ws = wb.Worksheet("Daily Charges");

        var headers = ws.Row(1).CellsUsed().Select(c => c.GetString());
        Assert.DoesNotContain(headers, h => h.Contains("driver", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Workbook_total_row_matches_the_grand_total()
    {
        var data = Build();
        using var wb = Open(new DailyChargeSpreadsheet(data, new ReportBranding(), false));
        var ws = wb.Worksheet("Daily Charges");
        var last = ws.LastRowUsed()!.RowNumber();

        Assert.Equal("Total", ws.Cell(last, 1).GetString());
        Assert.Equal(data.GrandTotal, ws.Cell(last, ws.LastColumnUsed()!.ColumnNumber()).GetValue<decimal>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pdf_renders(bool internalCopy)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var bytes = new DailyChargeDocument(Build("Housebill"), new ReportBranding(), internalCopy).Generate();

        Assert.True(bytes.Length > 1000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
    }

    private static XLWorkbook Open(DailyChargeSpreadsheet sheet)
    {
        var stream = new MemoryStream();
        sheet.Generate(stream);
        stream.Position = 0;
        return new XLWorkbook(stream);
    }

    [Fact]
    public void Jobs_of_other_clients_are_left_out_when_a_client_is_given()
    {
        var raw = new PriceDetailReportRaw
        {
            Headers = [Header(1, "KT100", "HB-1", null), Header(2, "KT200", "HB-2", null, clientId: 9)],
            CurrentLines = [Line(1, "ATL to CLT", 90m), Line(2, "ATL to CLT", 50m)],
            History = []
        };

        var data = DailyChargeReportData.From(PriceDetailReportData.From(raw, Info()), "TForce", null, Day, Day, 7);

        Assert.Equal(["KT100"], data.Rows.Select(r => r.JobNo));
    }

    [Fact]
    public void Stop_miles_on_a_zone_job_do_not_turn_it_into_a_mileage_job()
    {
        var raw = new PriceDetailReportRaw
        {
            Headers = [Header(1, "KT100", "HB-1", null)],
            CurrentLines = [Line(1, "ATL to CLT", 90m), Line(1, "Stop Miles (12 mi)", 23.40m)],
            History = []
        };

        var row = DailyChargeReportData.From(PriceDetailReportData.From(raw, Info()), "TForce", null, Day, Day)
            .Rows.Single();

        Assert.Equal("ATL to CLT", row.RatingBasis);
        Assert.Equal(90m, row.Base);
        Assert.Equal(23.40m, row.Charges[DailyChargeColumn.StopMiles]);
    }

    [Theory]
    [InlineData("Weight Charge")]
    [InlineData("Cubic")]
    [InlineData("Dangerous Goods")]
    [InlineData("Remote Area Surcharge")]
    public void Zone_job_keeps_the_lane_as_base_when_a_weight_cubic_hazmat_or_surcharge_line_comes_first(string first)
    {
        var raw = new PriceDetailReportRaw
        {
            Headers = [Header(1, "KT100", "HB-1", null)],
            CurrentLines = [Line(1, first, 12m), Line(1, "ATL to CLT", 90m)],
            History = []
        };

        var row = DailyChargeReportData.From(PriceDetailReportData.From(raw, Info()), "TForce", null, Day, Day)
            .Rows.Single();

        Assert.Equal("ATL to CLT", row.RatingBasis);
        Assert.Equal(90m, row.Base);
        Assert.Equal(12m, row.Charges[DailyChargeColumn.Other]);
    }
    private static DailyChargeReportData Build(string heading = null)
    {
        var raw = new PriceDetailReportRaw
        {
            Headers =
            [
                Header(1, "KT100", "HB-1", 375m),
                Header(2, "KT200", "HB-2", null),
                Header(3, "KT300", "HB-3", null, true)
            ],
            CurrentLines =
            [
                Line(1, "Distance (15 mi incl., 360 mi charged)", 732.00m),
                Line(1, "Base Fuel", 183.00m),
                Line(1, "Lodging", 125.00m),
                Line(1, "After Hours", 25.00m),
                Line(1, "Tolls", 55.85m),
                Line(2, "ATL to CLT", 90m),
                Line(2, "ATL to CLT Fuel", 22.5m),
                Line(3, "ATL to CLT", 10m)
            ],
            History =
            [
                new PricingChangeRow
                {
                    JobId = 1, ChangeType = "JobUpdate", FieldName = "PricingChangeReason", OldValue = "100",
                    NewValue = "92", Comments = Reason, AtUtc = Day, UpdatedByType = "Staff", StaffFirstName = "Victor"
                },
                new PricingChangeRow
                {
                    JobId = 3, ChangeType = "JobUpdate", FieldName = "PricingChangeReason", Comments = "voided job",
                    AtUtc = Day, UpdatedByType = "Staff", StaffFirstName = "Victor"
                }
            ]
        };

        var source = PriceDetailReportData.From(raw, Info());
        return DailyChargeReportData.From(source, "TForce", heading, Day, Day);
    }

    private static PriceDetailHeaderRow Header(int id, string jobNo, string reference, decimal? distance,
        bool isVoid = false, int clientId = 7) =>
        new()
        {
            JobId = id, JobNo = jobNo, ClientId = clientId, ClientName = "TForce", Reference = reference,
            TotalDistance = distance, Void = isVoid
        };

    private static PriceDetailLineRow Line(int jobId, string name, decimal amount) =>
        new() { JobId = jobId, ChargeName = name, ChargeAmount = amount };

    private static ITenantInfoService Info()
    {
        var m = Substitute.For<ITenantInfoService>();
        m.ConvertUtcToTenantTimeZone(Arg.Any<DateTime>())
            .Returns(ci => new DateTimeOffset(ci.Arg<DateTime>(), TimeSpan.Zero));
        m.IsUsTenant().Returns(true);
        m.GetCulture().Returns(System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        return m;
    }
}
