using DespatchWeb.EntityClasses;
using DespatchWeb.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace DespatchWeb.Filters;

/// <summary>
/// Refuses (409) putting a courier on jobs that <see cref="AllocationRules"/> forbids: a Client Driver courier on
/// anyone else's job, or anyone else's courier on a Client Driver job. Paths are read as in
/// <see cref="RequireScopeAttribute"/>. Runs before the action, so the action's own catch-all can't turn it into a 500.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = true)]
public sealed class RequireAllocationAttribute(string jobIdsPath, string courierIdPath, bool archived = false)
    : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var courierId = RequireScopeAttribute.ReadIds(context.ActionArguments, courierIdPath).FirstOrDefault();
        if (courierId > 0)
        {
            var jobIds = RequireScopeAttribute.ReadIds(context.ActionArguments, jobIdsPath).Distinct().ToList();
            var factory = context.HttpContext.RequestServices.GetRequiredService<IDbContextFactory<DespatchContext>>();
            await using var db = await factory.CreateDbContextAsync(context.HttpContext.RequestAborted);

            var refusal = await AllocationRules.RefusalAsync(db, jobIds, courierId, archived,
                context.HttpContext.RequestAborted);
            if (refusal is not null)
            {
                Log.Warning("Allocation refused: courier {CourierId} on jobs {JobIds} for {Method} {Path}",
                    courierId, jobIds, context.HttpContext.Request.Method, context.HttpContext.Request.Path);
                context.Result = new ConflictObjectResult(refusal);
                return;
            }
        }

        await next();
    }
}
