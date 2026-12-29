using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using PropertyManagement.Repositories;
using PropertyManagement.Services;

namespace PropertyManagement.Security;

/// <summary>
/// Makes changes to one client's records wait for each other, so two people saving at the same moment, or a double click,
/// cannot slip past a rule. Reading never waits. Endpoints that need no sign-in take their turn in their own service.
/// </summary>
public sealed class OneChangeAtATime(ITurns turns, CurrentOrganization organization) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
        {
            await next();
            return;
        }

        using var turn = await turns.WaitAsync(TurnFor.Client(organization.ChosenId), context.HttpContext.RequestAborted);
        await next();
    }
}
