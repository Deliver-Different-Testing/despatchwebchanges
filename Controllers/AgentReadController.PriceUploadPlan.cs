#nullable enable
using DeliverDifferent.AgentAccess;
using DespatchWeb.Services.AgentRead;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DespatchWeb.Controllers;

public partial class AgentReadController
{
    /// <summary>A POST because the rows are a body; it only reads, and is one of the package's read-only POST routes.</summary>
    [HttpPost("/Agent/Read/price-upload-plan")]
    [AgentAccessible(AgentCapabilities.ToolPriceUploadPlan)]
    [Authorize(Policy = AgentCapabilities.PolicyPrefix + AgentCapabilities.ToolPriceUploadPlan)]
    public Task<IResult> PriceUploadPlan(
        [FromServices] IAgentPriceUploadPlanService plan,
        [FromBody] PriceUploadPlanRequest? request) =>
        Respond(() => plan.PlanAsync(request, HttpContext.RequestAborted));
}
