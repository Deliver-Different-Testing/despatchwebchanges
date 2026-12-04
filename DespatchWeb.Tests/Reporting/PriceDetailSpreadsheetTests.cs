using ClosedXML.Excel;
using DeliverDifferentReporting.Models;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Dto;
using DespatchWeb.Reporting;
using NSubstitute;

namespace DespatchWeb.Tests.Reporting;

public class PriceDetailSpreadsheetTests
{
    private const string Reason = "Driver confirmed 92 miles";

    private static readonly DateTime Day = new(2026, 11, 20);

    [Fact]
    public void Change_log_sheet_has_a_Reason_column_holding_the_reason()
    {
        using var wb = Open();

        var log = wb.Worksheet("Change Log");
        Assert.Equal("Reason", log.Cell(1, 8).GetString());
        Assert.Contains(log.CellsUsed(), c => c.Address.ColumnNumber == 8 && c.GetString() == Reason);
    }

    private static XLWorkbook Open()
    {
        var raw = new PriceDetailReportRaw
        {
            Headers =
            [
                new PriceDetailHeaderRow
                {
                    JobId = 1, JobNo = "KT100", ClientId = 7, ClientName = "TForce", Reference = "HB-1",
                    TotalDistance = 92m
                }
            ],
            CurrentLines = [new PriceDetailLineRow { JobId = 1, ChargeName = "Distance", ChargeAmount = 180.15m }],
            History =
            [
                new PricingChangeRow
                {
                    JobId = 1, ChangeType = "JobUpdate", FieldName = "PricingChangeReason", OldValue = "100",
                    NewValue = "92", Comments = Reason, AtUtc = Day, UpdatedByType = "Staff", StaffFirstName = "Victor"
                }
            ]
        };

        var info = Substitute.For<ITenantInfoService>();
        info.ConvertUtcToTenantTimeZone(Arg.Any<DateTime>())
            .Returns(ci => new DateTimeOffset(ci.Arg<DateTime>(), TimeSpan.Zero));
        info.IsUsTenant().Returns(true);
        info.GetCulture().Returns(System.Globalization.CultureInfo.GetCultureInfo("en-US"));

        var data = PriceDetailReportData.From(raw, info);
        using var stream = new MemoryStream();
        new PriceDetailSpreadsheet(data, new ReportBranding()).Generate(stream);
        stream.Position = 0;
        return new XLWorkbook(stream);
    }
}
