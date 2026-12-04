#nullable enable
using DeliverDifferent.AgentAccess;
using DespatchWeb.Services.AgentRead;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DespatchWeb.Controllers;

public partial class AgentReadController
{
    [HttpGet("/Agent/Read/price-explain")]
    [AgentAccessible(AgentCapabilities.ToolPriceExplain)]
    [Authorize(Policy = AgentCapabilities.PolicyPrefix + AgentCapabilities.ToolPriceExplain)]
    public Task<IResult> PriceExplain(
        [FromServices] IAgentPriceExplainService explain,
        string? job,
        [FromQuery(Name = "job_id")] int? jobId,
        string? depth) =>
        Respond(() => explain.GetAsync(job, jobId, depth, HttpContext.RequestAborted));
}
