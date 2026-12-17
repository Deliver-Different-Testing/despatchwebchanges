using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Quotes;
using DespatchWeb.Services.Quotes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace DespatchWeb.Controllers;

[Authorize]
public class QuoteController(IQuoteService service, ITenantInfoService tenantInfo, IBookingQuoteClient bookingClient) : Controller
{
    private bool IsStaff => QuoteRules.IsStaffClientType(tenantInfo.GetClientTypeId());

    [HttpPost]
    public async Task<IActionResult> List([FromBody] QuoteListRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            return Ok(await service.ListAsync(request ?? new QuoteListRequest(), ct));
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(List));
        }
    }

    [HttpGet]
    public async Task<IActionResult> Get(int jobId, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            var detail = await service.GetAsync(jobId, ct);
            return detail is null ? NotFound() : Ok(detail);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(Get));
        }
    }

    [HttpPost]
    public async Task<IActionResult> Accept([FromBody] QuoteAcceptRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            var result = await service.AcceptAsync(request, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(Accept));
        }
    }

    [HttpPost]
    public async Task<IActionResult> Void([FromBody] QuoteJobRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            var result = await service.VoidAsync(request.JobId, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(Void));
        }
    }

    [HttpPost]
    public async Task<IActionResult> Unvoid([FromBody] QuoteJobRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            var result = await service.UnvoidAsync(request.JobId, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(Unvoid));
        }
    }

    [HttpPost]
    public async Task<IActionResult> Email([FromBody] QuoteEmailRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        if (request.To.Length == 0 || request.To.All(string.IsNullOrWhiteSpace))
        {
            return BadRequest(new QuoteResult { Success = false, Message = "Enter at least one email address." });
        }

        try
        {
            var result = await bookingClient.EmailAsync(request.JobId, request.To, Request.Headers.Cookie.ToString(), ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(Email));
        }
    }

    [HttpPost]
    public async Task<IActionResult> AddressCompleted([FromBody] QuoteAddressCheckRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            var result = await service.CheckAddressAsync(request, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(AddressCompleted));
        }
    }

    [HttpPost]
    public async Task<IActionResult> AddCustomCharge([FromBody] QuoteCustomChargeRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            var result = await service.AddCustomChargeAsync(request, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(AddCustomCharge));
        }
    }

    [HttpPost]
    public async Task<IActionResult> RemoveCustomCharge([FromBody] QuoteRemoveChargeRequest request, CancellationToken ct)
    {
        if (!IsStaff) return Forbid();
        try
        {
            var result = await service.RemoveCustomChargeAsync(request, ct);
            return result.Success ? Ok(result) : BadRequest(result);
        }
        catch (Exception ex)
        {
            return Failed(ex, nameof(RemoveCustomCharge));
        }
    }

    private IActionResult Failed(Exception ex, string action)
    {
        Log.Error(ex, "{Message}", ErrorMessageStringFormatter.FormatForLogging(ex, nameof(QuoteController), action));
        return StatusCode(500, ErrorMessageStringFormatter.Format(ex));
    }
}
