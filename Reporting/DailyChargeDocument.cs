#nullable enable
using DeliverDifferentReporting.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace DespatchWeb.Reporting;

public sealed class DailyChargeDocument(DailyChargeReportData data, ReportBranding branding, bool internalCopy)
{
    private const float FontSize = 8f;

    public byte[] Generate() => Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4.Landscape());
            page.Margin(24);
            page.DefaultTextStyle(t => t.FontSize(FontSize));
            page.Header().Column(col =>
            {
                col.Item().Text($"Daily charge report: {data.ClientName}").FontSize(14).Bold();
                col.Item().Text(DateRange()).FontColor(Colors.Grey.Darken1);
                if (internalCopy)
                {
                    col.Item().Text("Internal copy").FontColor(Colors.Red.Darken2).Bold();
                }

                col.Item().PaddingBottom(6);
            });
            page.Content().Column(col =>
            {
                col.Item().Element(ComposeCharges);
                if (internalCopy && data.ChangeLog.Count > 0)
                {
                    col.Item().PaddingTop(16).Text("Change log").FontSize(11).Bold();
                    col.Item().Element(ComposeChangeLog);
                }
            });
            page.Footer().AlignRight().Text(t =>
            {
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });
    }).GeneratePdf();

    private string DateRange() =>
        data.FromDate.Date == data.ToDate.Date
            ? data.FromDate.ToString("d", data.Culture)
            : $"{data.FromDate.ToString("d", data.Culture)} to {data.ToDate.ToString("d", data.Culture)}";

    private string Money(decimal v) => v.ToString("C2", data.Culture);

    private void ComposeCharges(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(c =>
        {
            c.ConstantColumn(62);
            c.RelativeColumn(1.2f);
            c.RelativeColumn(1.4f);
            c.ConstantColumn(44);
            c.RelativeColumn();
            c.RelativeColumn();
            foreach (var _ in data.Columns)
            {
                c.RelativeColumn();
            }

            c.RelativeColumn();
        });

        var headers = new List<string>
            { "Job #", data.ReferenceHeading, "Rating basis", "Miles", "Base", "Fuel" };
        headers.AddRange(data.Columns.Select(DailyChargeReportData.Heading));
        headers.Add("Total");

        table.Header(h =>
        {
            foreach (var text in headers)
            {
                h.Cell().Element(HeaderCell).Text(text);
            }
        });

        foreach (var row in data.Rows)
        {
            table.Cell().Element(BodyCell).Text(row.JobNo);
            table.Cell().Element(BodyCell).Text(row.Reference);
            table.Cell().Element(BodyCell).Text(row.RatingBasis);
            table.Cell().Element(BodyCell).AlignRight().Text(row.BillableMiles?.ToString("0.##", data.Culture) ?? string.Empty);
            table.Cell().Element(BodyCell).AlignRight().Text(Money(row.Base));
            table.Cell().Element(BodyCell).AlignRight().Text(Money(row.Fuel));
            foreach (var col in data.Columns)
            {
                var v = row.Charges.GetValueOrDefault(col);
                table.Cell().Element(BodyCell).AlignRight().Text(v == 0m ? string.Empty : Money(v));
            }

            table.Cell().Element(BodyCell).AlignRight().Text(Money(row.Total));
        }

        table.Cell().Element(TotalCell).Text("Total").Bold();
        foreach (var _ in Enumerable.Range(0, 3))
        {
            table.Cell().Element(TotalCell);
        }

        table.Cell().Element(TotalCell).AlignRight().Text(Money(data.TotalBase)).Bold();
        table.Cell().Element(TotalCell).AlignRight().Text(Money(data.TotalFuel)).Bold();
        foreach (var col in data.Columns)
        {
            table.Cell().Element(TotalCell).AlignRight().Text(Money(data.TotalOf(col))).Bold();
        }

        table.Cell().Element(TotalCell).AlignRight().Text(Money(data.GrandTotal)).Bold();
    });

    private void ComposeChangeLog(IContainer container) => container.Table(table =>
    {
        table.ColumnsDefinition(c =>
        {
            c.ConstantColumn(62);
            c.ConstantColumn(78);
            c.RelativeColumn(1f);
            c.RelativeColumn(1.4f);
            c.RelativeColumn(1.2f);
            c.RelativeColumn(1.2f);
            c.RelativeColumn(2f);
        });

        table.Header(h =>
        {
            foreach (var text in new[] { "Job #", "When", "Who", "Field", "Old", "New", "Reason" })
            {
                h.Cell().Element(HeaderCell).Text(text);
            }
        });

        foreach (var e in data.ChangeLog)
        {
            table.Cell().Element(BodyCell).Text(e.JobNo);
            table.Cell().Element(BodyCell).Text(e.WhenLocal.DateTime.ToString("g", data.Culture));
            table.Cell().Element(BodyCell).Text(e.Who);
            table.Cell().Element(BodyCell).Text(e.Field);
            table.Cell().Element(BodyCell).Text(e.Old ?? string.Empty);
            table.Cell().Element(BodyCell).Text(e.New ?? string.Empty);
            table.Cell().Element(BodyCell).Text(e.Reason ?? string.Empty);
        }
    });

    private IContainer HeaderCell(IContainer c)
    {
        var bg = string.IsNullOrWhiteSpace(branding.PrimaryColour) ? "#1F3864" : branding.PrimaryColour;
        return c.Background(bg).Padding(3).DefaultTextStyle(t => t.FontColor(Colors.White).Bold());
    }

    private static IContainer BodyCell(IContainer c) =>
        c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3);

    private static IContainer TotalCell(IContainer c) =>
        c.BorderTop(1).BorderColor(Colors.Grey.Darken2).Padding(3);
}
