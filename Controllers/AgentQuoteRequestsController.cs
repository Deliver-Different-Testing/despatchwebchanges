using DespatchWeb.Interfaces;
using DespatchWeb.Services.AgentCost;
using DespatchWeb.Services.Configurator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DespatchWeb.Controllers;

/// <summary>
/// Dispatch's door to agent quote requests. The rules and data live in the configurator; this passes the user's
/// request through with the service token and returns the configurator's answer unchanged.
/// </summary>
[Authorize]
[ApiController]
[Route("api/agent-quote-requests")]
public class AgentQuoteRequestsController(
    IConfiguratorQuoteRequestClient configurator,
    IScopeProvider scopeProvider,
    DespatchWeb.Services.AgentCost.ILineCostStore jobStore) : ControllerBase
{
    [HttpPost("preview")]
    public Task<IActionResult> Preview([FromBody] System.Text.Json.JsonElement body, CancellationToken ct) =>
        Forward(HttpMethod.Post, "/preview", body.GetRawText(), ct);

    [HttpPost]
    public Task<IActionResult> Create([FromBody] System.Text.Json.JsonElement body, CancellationToken ct) =>
        Forward(HttpMethod.Post, string.Empty, body.GetRawText(), ct);

    [HttpGet]
    public Task<IActionResult> GetForJob([FromQuery] int jobId, CancellationToken ct) =>
        jobId > 0 ? Forward(HttpMethod.Get, $"?jobId={jobId}", null, ct) : Task.FromResult<IActionResult>(BadRequest(new { error = "jobId is required" }));

    [HttpPost("{quoteId:int}/choose")]
    public Task<IActionResult> Choose(int quoteId, [FromQuery] int jobId, CancellationToken ct) =>
        ChangeChoiceAsync(quoteId, jobId, "choose", ct);

    [HttpPost("{quoteId:int}/unchoose")]
    public Task<IActionResult> Unchoose(int quoteId, [FromQuery] int jobId, CancellationToken ct) =>
        ChangeChoiceAsync(quoteId, jobId, "unchoose", ct);

    // Assign records the agreed price as the leg's cost, so once the quote's own job has an agent the choice is locked.
    // The job is read off the quote, not trusted from the caller, so naming some other unassigned job gets nowhere.
    private async Task<IActionResult> ChangeChoiceAsync(int quoteId, int jobId, string action, CancellationToken ct)
    {
        if (jobId <= 0)
        {
            return BadRequest(new { error = "jobId is required" });
        }

        if (CallerUserId() is not { } userId)
        {
            return Forbid();
        }

        var legs = await configurator.SendAsync(HttpMethod.Get, $"?jobId={jobId}", null, userId, ct);
        if (legs.Status != StatusCodes.Status200OK || legs.Body is null)
        {
            return ServiceLinkFailure(legs.Status);
        }

        var quoteJobId = QuoteJobId(legs.Body, quoteId);
        if (quoteJobId is null)
        {
            return NotFound(new { error = "That quote is not on this job." });
        }

        if (await jobStore.JobHasAgentAsync(quoteJobId.Value, ct))
        {
            return Conflict(new { error = "An agent is already assigned to this job, so the choice can no longer be changed." });
        }

        return await Forward(HttpMethod.Post, $"/{quoteId}/{action}", null, ct);
    }

    private static int? QuoteJobId(string body, int quoteId)
    {
        try
        {
            var legs = System.Text.Json.JsonSerializer.Deserialize<QuoteLegs>(body, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            return legs?.Legs?.FirstOrDefault(l => l.Replies?.Any(r => r.QuoteId == quoteId) == true)?.JobId;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private sealed record QuoteLegs(List<QuoteLeg>? Legs);

    private sealed record QuoteLeg(int JobId, List<QuoteReply>? Replies);

    private sealed record QuoteReply(int QuoteId);

    [HttpGet("agents")]
    public Task<IActionResult> SearchAgents([FromQuery] string? airport, [FromQuery] string? area, CancellationToken ct)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(airport)) query.Add($"airport={Uri.EscapeDataString(airport.Trim())}");
        if (!string.IsNullOrWhiteSpace(area)) query.Add($"area={Uri.EscapeDataString(area.Trim())}");
        return Forward(HttpMethod.Get, query.Count == 0 ? "/agents" : $"/agents?{string.Join('&', query)}", null, ct);
    }

    [HttpPut("{quoteId:int}/reply")]
    public Task<IActionResult> EnterReply(int quoteId, [FromBody] System.Text.Json.JsonElement body, CancellationToken ct) =>
        Forward(HttpMethod.Put, $"/{quoteId}/reply", body.GetRawText(), ct);

    private int? CallerUserId()
    {
        // Deny by default: only unrestricted tenant staff. Customers, network partners and client drivers have no
        // business choosing an agent, and a branch-limited user could name a job outside their branches, which the
        // configurator (it only sees the job id) cannot check.
        if (scopeProvider.Scope is not { } scope
            || !(scope.IsTenant || scope.IsDfAdmin)
            || scope.IsAgentScoped
            || scope.IsBranchScoped)
        {
            return null;
        }

        return int.TryParse(User.FindFirst("UserID")?.Value, out var userId) && userId > 0 ? userId : null;
    }

    private async Task<IActionResult> Forward(HttpMethod method, string path, string? json, CancellationToken ct)
    {
        if (CallerUserId() is not { } userId)
        {
            return Forbid();
        }

        var result = await configurator.SendAsync(method, path, json, userId, ct);

        return result.Status is StatusCodes.Status504GatewayTimeout or StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or >= 500
            ? ServiceLinkFailure(result.Status)
            : new ContentResult { StatusCode = result.Status, Content = result.Body, ContentType = "application/json" };
    }

    // 401/403/5xx from the configurator are about the service link, not this user. Passing a 401 on would look
    // like an expired session to the SPA and sign the user out.
    private IActionResult ServiceLinkFailure(int status) => status switch
    {
        StatusCodes.Status504GatewayTimeout => StatusCode(status, new { error = "No answer from the quote service. Refresh to see whether it went through." }),
        StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or >= 500
            => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Agent quote requests are unavailable right now." }),
        _ => StatusCode(status, new { error = "The quote service could not be read." })
    };
}
