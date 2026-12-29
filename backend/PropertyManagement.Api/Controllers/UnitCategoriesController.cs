using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1")]
[Tags("Unit categories")]
[Authorize(Permissions.PropertiesView)]
public sealed class UnitCategoriesController(IUnitCategoryService categories) : ApiController
{
    [HttpGet("properties/{propertyId:guid}/unit-categories")]
    [EndpointSummary("List a property's unit categories")]
    public async Task<ActionResult<IReadOnlyList<UnitCategoryResponse>>> List(
        Guid propertyId, CancellationToken cancellationToken) =>
        Respond(await categories.ListAsync(propertyId, cancellationToken));

    [HttpPost("properties/{propertyId:guid}/unit-categories")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Add a unit category")]
    [ProducesResponseType<UnitCategoryResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<UnitCategoryResponse>> Create(
        Guid propertyId, NewUnitCategoryRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await categories.CreateAsync(propertyId, request, cancellationToken),
            nameof(Get), category => new { unitCategoryId = category.Id });

    [HttpGet("unit-categories/{unitCategoryId:guid}")]
    [EndpointSummary("Get one unit category")]
    public async Task<ActionResult<UnitCategoryResponse>> Get(
        Guid unitCategoryId, CancellationToken cancellationToken) =>
        Respond(await categories.GetAsync(unitCategoryId, cancellationToken));

    [HttpPut("unit-categories/{unitCategoryId:guid}")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Update a unit category")]
    public async Task<ActionResult<UnitCategoryResponse>> Update(
        Guid unitCategoryId, UnitCategoryRequest request, CancellationToken cancellationToken) =>
        Respond(await categories.UpdateAsync(unitCategoryId, request, cancellationToken));

    [HttpPut("unit-categories/{unitCategoryId:guid}/attributes")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Replace a category's attribute values")]
    public async Task<ActionResult<UnitCategoryResponse>> SetAttributes(
        Guid unitCategoryId, AttributeValuesRequest request, CancellationToken cancellationToken) =>
        Respond(await categories.SetAttributesAsync(
            unitCategoryId, request.Values, cancellationToken, request.Version));

    [HttpPost("unit-categories/{unitCategoryId:guid}/activate")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Let a category take new units again")]
    public async Task<ActionResult<UnitCategoryResponse>> Activate(
        Guid unitCategoryId, CancellationToken cancellationToken) =>
        Respond(await categories.SetActiveAsync(unitCategoryId, isActive: true, cancellationToken));

    [HttpPost("unit-categories/{unitCategoryId:guid}/deactivate")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Stop a category taking new units")]
    public async Task<ActionResult<UnitCategoryResponse>> Deactivate(
        Guid unitCategoryId, CancellationToken cancellationToken) =>
        Respond(await categories.SetActiveAsync(unitCategoryId, isActive: false, cancellationToken));
}
