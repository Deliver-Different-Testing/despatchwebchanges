using DespatchWeb.Interfaces;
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
    IScopeProvider scopeProvider) : ControllerBase
{
    [HttpPost("preview")]
    public Task<IActionResult> Preview([FromBody] System.Text.Json.JsonElement body, CancellationToken ct) =>
        Forward(HttpMethod.Post, "/preview", body.GetRawText(), ct);

    [HttpPost]
    public Task<IActionResult> Create([FromBody] System.Text.Json.JsonElement body, CancellationToken ct) =>
        Forward(HttpMethod.Post, string.Empty, body.GetRawText(), ct);

    [HttpGet]
    public Task<IActionResult> GetForJob([FromQuery] int jobId, CancellationToken ct) =>
        Forward(HttpMethod.Get, $"?jobId={jobId}", null, ct);

    [HttpPost("{quoteId:int}/choose")]
    public Task<IActionResult> Choose(int quoteId, CancellationToken ct) =>
        Forward(HttpMethod.Post, $"/{quoteId}/choose", null, ct);

    [HttpPut("{quoteId:int}/reply")]
    public Task<IActionResult> EnterReply(int quoteId, [FromBody] System.Text.Json.JsonElement body, CancellationToken ct) =>
        Forward(HttpMethod.Put, $"/{quoteId}/reply", body.GetRawText(), ct);

    private async Task<IActionResult> Forward(HttpMethod method, string path, string? json, CancellationToken ct)
    {
        // Deny by default: only unrestricted tenant staff. Customers, network partners and client drivers have no
        // business choosing an agent, and a branch-limited user could name a job outside their branches, which the
        // configurator (it only sees the job id) cannot check.
        if (scopeProvider.Scope is not { } scope
            || !(scope.IsInternal || scope.IsTenant || scope.IsDfAdmin)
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
        return result.Status == StatusCodes.Status503ServiceUnavailable
            ? StatusCode(result.Status, new { error = "Agent quote requests are unavailable right now." })
            : new ContentResult { StatusCode = result.Status, Content = result.Body, ContentType = "application/json" };
    }
}
