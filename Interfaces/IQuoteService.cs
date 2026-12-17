using DespatchWeb.Models.Quotes;

namespace DespatchWeb.Interfaces;

public interface IQuoteService
{
    Task<List<QuoteRowModel>> ListAsync(QuoteListRequest request, CancellationToken ct);

    Task<QuoteDetailModel?> GetAsync(int jobId, CancellationToken ct);

    Task<QuoteResult> AcceptAsync(QuoteAcceptRequest request, CancellationToken ct);

    Task<QuoteResult> VoidAsync(int jobId, CancellationToken ct);

    Task<QuoteResult> UnvoidAsync(int jobId, CancellationToken ct);

    Task<QuoteAddressCheckResult> CheckAddressAsync(QuoteAddressCheckRequest request, CancellationToken ct);

    Task<QuoteResult> AddCustomChargeAsync(QuoteCustomChargeRequest request, CancellationToken ct);

    Task<QuoteResult> RemoveCustomChargeAsync(QuoteRemoveChargeRequest request, CancellationToken ct);
}
