using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace PropertyManagement.Controllers;

/// <summary>
/// Describes what each endpoint returns when it succeeds. The framework stops doing that by itself once an endpoint lists
/// its errors, and then code generated from the API description would have no types.
/// </summary>
public sealed class SuccessResponses : IActionModelConvention
{
    public void Apply(ActionModel action)
    {
        if (!action.Filters.OfType<IApiResponseMetadataProvider>().Any(response => response.StatusCode is >= 200 and < 300))
        {
            action.Filters.Add(new ProducesResponseTypeAttribute(StatusCodes.Status200OK));
        }
    }
}
