#nullable enable
using ClosedXML.Excel;
using DeliverDifferentReporting.Models;

namespace DespatchWeb.Reporting;

public sealed class DailyChargeSpreadsheet(DailyChargeReportData data, ReportBranding branding, bool internalCopy)
{
    private string MoneyFormat => $"\"{data.Culture.NumberFormat.CurrencySymbol}\"#,##0.00";

    public void Generate(Stream stream)
    {
        using var wb = new XLWorkbook();
        ComposeCharges(wb);
        if (internalCopy)
        {
            ComposeChangeLog(wb);
        }

        wb.SaveAs(stream);
    }

    private void ComposeCharges(XLWorkbook wb)
    {
        var ws = wb.Worksheets.Add("Daily Charges");
        var headers = new List<string> { "Job #", data.ReferenceHeading, "Rating basis", "Billable miles", "Base", "Fuel" };
        headers.AddRange(data.Columns.Select(DailyChargeReportData.Heading));
        headers.Add("Total");
        WriteHeaderRow(ws, headers);

        var r = 2;
        foreach (var row in data.Rows)
        {
            var c = 1;
            ws.Cell(r, c++).Value = row.JobNo;
            ws.Cell(r, c++).Value = row.Reference;
            ws.Cell(r, c++).Value = row.RatingBasis;
            if (row.BillableMiles is { } miles)
            {
                ws.Cell(r, c).Value = miles;
            }

            c++;
            Money(ws.Cell(r, c++), row.Base);
            Money(ws.Cell(r, c++), row.Fuel);
            foreach (var col in data.Columns)
            {
                var v = row.Charges.GetValueOrDefault(col);
                if (v != 0m)
                {
                    Money(ws.Cell(r, c), v);
                }

                c++;
            }

            Money(ws.Cell(r, c), row.Total);
            r++;
        }

        var t = 1;
        ws.Cell(r, t++).Value = "Total";
        t += 3;
        Money(ws.Cell(r, t++), data.TotalBase);
        Money(ws.Cell(r, t++), data.TotalFuel);
        foreach (var col in data.Columns)
        {
            Money(ws.Cell(r, t++), data.TotalOf(col));
        }

        Money(ws.Cell(r, t), data.GrandTotal);
        ws.Range(r, 1, r, headers.Count).Style.Font.Bold = true;
        ws.Range(r, 1, r, headers.Count).Style.Border.TopBorder = XLBorderStyleValues.Thin;

        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();
    }

    private void ComposeChangeLog(XLWorkbook wb)
    {
        var ws = wb.Worksheets.Add("Change Log");
        WriteHeaderRow(ws, ["Job #", "When (local)", "Who", "Field", "Old", "New", "Reason"]);
        var r = 2;
        foreach (var e in data.ChangeLog)
        {
            ws.Cell(r, 1).Value = e.JobNo;
            ws.Cell(r, 2).Value = e.WhenLocal.DateTime;
            ws.Cell(r, 3).Value = e.Who;
            ws.Cell(r, 4).Value = e.Field;
            ws.Cell(r, 5).Value = e.Old ?? string.Empty;
            ws.Cell(r, 6).Value = e.New ?? string.Empty;
            ws.Cell(r, 7).Value = e.Reason ?? string.Empty;
            r++;
        }

        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();
    }

    private void WriteHeaderRow(IXLWorksheet ws, List<string> headers)
    {
        var bg = string.IsNullOrWhiteSpace(branding.PrimaryColour) ? "#1F3864" : branding.PrimaryColour;
        for (var i = 0; i < headers.Count; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml(bg);
            cell.Style.Alignment.WrapText = true;
        }
    }

    private void Money(IXLCell cell, decimal v)
    {
        cell.Value = v;
        cell.Style.NumberFormat.Format = MoneyFormat;
    }
}
