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
    public Task<IActionResult> Choose(int quoteId, CancellationToken ct) =>
        Forward(HttpMethod.Post, $"/{quoteId}/choose", null, ct);

    [HttpPost("{quoteId:int}/unchoose")]
    public async Task<IActionResult> Unchoose(int quoteId, [FromQuery] int jobId, CancellationToken ct)
    {
        if (jobId <= 0)
        {
            return BadRequest(new { error = "jobId is required" });
        }

        // Assign records the agreed price as the job's cost, so the choice behind it can no longer change.
        if (await jobStore.JobHasAgentAsync(jobId, ct))
        {
            return Conflict(new { error = "An agent is already assigned to this job, so the choice can no longer be changed." });
        }

        return await Forward(HttpMethod.Post, $"/{quoteId}/unchoose", null, ct);
    }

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

    private async Task<IActionResult> Forward(HttpMethod method, string path, string? json, CancellationToken ct)
    {
        // Deny by default: only unrestricted tenant staff. Customers, network partners and client drivers have no
        // business choosing an agent, and a branch-limited user could name a job outside their branches, which the
        // configurator (it only sees the job id) cannot check.
        if (scopeProvider.Scope is not { } scope
            || !(scope.IsTenant || scope.IsDfAdmin)
            || scope.IsAgentScoped
            || scope.IsBranchScoped)
        {
            return Forbid();
        }

        if (!int.TryParse(User.FindFirst("UserID")?.Value, out var userId) || userId <= 0)
        {
            return Forbid();
        }

        var result = await configurator.SendAsync(method, path, json, userId, ct);

        // 401/403/5xx from the configurator are about the service link, not this user. Passing a 401 on would look
        // like an expired session to the SPA and sign the user out.
        return result.Status switch
        {
            StatusCodes.Status504GatewayTimeout => StatusCode(result.Status, new { error = "No answer from the quote service. Refresh to see whether it went through." }),
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or >= 500
                => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Agent quote requests are unavailable right now." }),
            _ => new ContentResult { StatusCode = result.Status, Content = result.Body, ContentType = "application/json" }
        };
    }
}
