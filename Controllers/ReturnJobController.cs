#nullable enable
using DespatchWeb.Constants;
using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.Returns;
using DespatchWeb.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace DespatchWeb.Controllers;

[ApiController]
[Authorize]
public class ReturnJobController(
    IReturnJobService returnJobService,
    IAccessKeyService accessKeys,
    ITenantInfoService infoService) : ControllerBase
{
    /// <summary>
    /// Books a return to sender for a job. 403 when the caller lacks the Book return action; 404 when the job is
    /// not visible to the caller.
    /// </summary>
    [HttpPost("/api/jobs/{id:int}/return")]
    public async Task<IActionResult> Return(int id, [FromBody] ReturnJobRequest? request, CancellationToken ct)
    {
        if (!await accessKeys.HasAsync(DashboardFeatureKeys.BookReturn))
        {
            Log.Warning("Return to sender refused for job {JobId}: contact {ContactId} lacks {Action}", id,
                infoService.GetContactId(), DashboardFeatureKeys.BookReturn);
            return StatusCode(StatusCodes.Status403Forbidden, new {message = "You do not have permission to book returns."});
        }

        try
        {
            var result = await returnJobService.BookReturnAsync(id, request ?? new ReturnJobRequest(), ct);
            if (!result.Success)
            {
                return StatusCode(result.StatusCode ?? StatusCodes.Status400BadRequest, new {message = result.Message});
            }

            Log.Information("Return {ReturnJobId} booked for job {JobId} by contact {ContactId}", result.JobId, id,
                infoService.GetContactId());
            return Ok(new {jobId = result.JobId, jobNumber = result.JobNumber, amount = result.Amount, rateFailed = result.RateFailed, message = result.Message});
        }
        catch (Exception ex)
        {
            Log.Error(ex, "{Message}", ErrorMessageStringFormatter.FormatForLogging(ex, nameof(ReturnJobController), nameof(Return)));
            return StatusCode(StatusCodes.Status500InternalServerError, new {message = ErrorMessageStringFormatter.Format(ex)});
        }
    }

    /// <summary>The values the Return to sender drawer opens with. 403 without the action; 404 for an unseen job.</summary>
    [HttpGet("/api/jobs/{id:int}/return-draft")]
    public async Task<IActionResult> Draft(int id, CancellationToken ct)
    {
        if (!await accessKeys.HasAsync(DashboardFeatureKeys.BookReturn))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new {message = "You do not have permission to book returns."});
        }

        var draft = await returnJobService.GetDraftAsync(id, ct);
        return draft is null ? NotFound(new {message = "Job not found."}) : Ok(draft);
    }
}
