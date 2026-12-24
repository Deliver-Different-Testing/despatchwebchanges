namespace DespatchWeb.Models.Quotes;

public sealed class QuoteListRequest
{
    public bool ShowExpired { get; set; }
    public string? Search { get; set; }
}

public sealed class QuoteRowModel
{
    public int JobId { get; set; }
    public string JobNumber { get; set; } = "";
    public int? ClientId { get; set; }
    public string? ClientName { get; set; }
    public string? FromAddress { get; set; }
    public string? ToAddress { get; set; }
    public string? Service { get; set; }
    public string? BookedBy { get; set; }
    public decimal QuotedAmount { get; set; }
    public decimal? CurrentAmount { get; set; }
    public string Source { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? SentUtc { get; set; }
    public string? SentTo { get; set; }
    public DateTime? VoidedUtc { get; set; }
    public string? VoidReason { get; set; }
    public bool PricedToZipCentre { get; set; }
    public string State { get; set; } = QuoteRules.Open;
}

public sealed class QuoteDetailModel
{
    public QuoteRowModel Quote { get; set; } = new();
    public List<QuoteItemModel> Items { get; set; } = [];
    public List<QuoteChargeModel> Breakdown { get; set; } = [];
    public bool CanAddCustomCharge { get; set; }
}

public sealed class QuoteItemModel
{
    public int? Quantity { get; set; }
    public double? Weight { get; set; }
    public string? Notes { get; set; }
}

public sealed class QuoteChargeModel
{
    public int Id { get; set; }
    public bool IsCustom { get; set; }
    public string Name { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class QuoteAcceptRequest
{
    public int JobId { get; set; }
    public string? OrderNumber { get; set; }
    public bool ReadyNow { get; set; }
    public DateTime? ReadyDateTime { get; set; }
}

public sealed class QuoteJobRequest
{
    public int JobId { get; set; }
}

public sealed class QuoteEmailRequest
{
    public int JobId { get; set; }
    public string[] To { get; set; } = [];
}

public sealed class QuoteAddressCheckRequest
{
    public int JobId { get; set; }
    public bool RepriceDone { get; set; }
}

public sealed class QuoteAddressCheckResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public string Outcome { get; set; } = "";
    public decimal? PickupMiles { get; set; }
    public decimal? DeliveryMiles { get; set; }
    public int ToleranceMiles { get; set; }
}

public sealed class QuoteCustomChargeRequest
{
    public int JobId { get; set; }
    public string? Description { get; set; }
    public decimal Amount { get; set; }
}

public sealed class QuoteRemoveChargeRequest
{
    public int JobId { get; set; }
    public int PricingBreakdownId { get; set; }
}

public sealed class QuoteResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public int JobId { get; set; }
    public string State { get; set; } = "";
    public DateTime? ExpiresUtc { get; set; }
}
