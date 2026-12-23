#nullable enable
namespace DespatchWeb.EntityClasses;

public class JobCustom
{
    public int JobId { get; set; }
    public bool IsDocuments { get; set; }
    public string? DocumentDescription { get; set; }
    public string? ReasonForExport { get; set; }
    public string DutiesPaymentType { get; set; } = null!;
    public string? DutiesAccountNumber { get; set; }
    public string TermsOfSale { get; set; } = null!;
    public string? Currency { get; set; }
    public decimal TotalCustomsValue { get; set; }
}

public class JobCustomsCommodity
{
    public int JobId { get; set; }
    public int LineNumber { get; set; }
    public string Description { get; set; } = null!;
    public decimal Quantity { get; set; }
    public string QuantityUnits { get; set; } = null!;
    public decimal UnitPriceAmount { get; set; }
    public string Currency { get; set; } = null!;
    public decimal WeightKg { get; set; }
    public string CountryOfManufacture { get; set; } = null!;
    public string? HarmonizedCode { get; set; }
    public int NumberOfPieces { get; set; }
}
