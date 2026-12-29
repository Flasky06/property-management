using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1")]
[Tags("Units")]
[Authorize(Permissions.PropertiesView)]
public sealed class UnitsController(IUnitService units) : ApiController
{
    [HttpGet("properties/{propertyId:guid}/units")]
    [EndpointSummary("Search a property's units")]
    public async Task<ActionResult<Page<UnitSummary>>> Search(
        Guid propertyId, string? text, Guid? unitCategoryId, bool includeRetired, int? page, int? pageSize,
        CancellationToken cancellationToken) =>
        Respond(await units.SearchAsync(
            propertyId, new UnitSearch(text, unitCategoryId, includeRetired),
            new PageRequest(page, pageSize), cancellationToken));

    [HttpPost("properties/{propertyId:guid}/units")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Add a unit")]
    [ProducesResponseType<UnitResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<UnitResponse>> Create(
        Guid propertyId, UnitRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await units.CreateAsync(propertyId, request, cancellationToken),
            nameof(Get), unit => new { unitId = unit.Id });

    [HttpGet("units/{unitId:guid}")]
    [EndpointSummary("Get one unit with its spaces and attributes")]
    public async Task<ActionResult<UnitResponse>> Get(
        Guid unitId, CancellationToken cancellationToken) =>
        Respond(await units.GetAsync(unitId, cancellationToken));

    [HttpPut("units/{unitId:guid}")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Update a unit")]
    public async Task<ActionResult<UnitResponse>> Update(
        Guid unitId, UnitRequest request, CancellationToken cancellationToken) =>
        Respond(await units.UpdateAsync(unitId, request, cancellationToken));

    [HttpPut("units/{unitId:guid}/status")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Mark a unit available, out of service or retired")]
    public async Task<ActionResult<UnitResponse>> SetStatus(
        Guid unitId, OperationalStatusRequest request, CancellationToken cancellationToken) =>
        Respond(await units.SetStatusAsync(unitId, request.Status, cancellationToken, request.Version));

    [HttpPut("units/{unitId:guid}/attributes")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Replace a unit's own attribute values")]
    public async Task<ActionResult<UnitResponse>> SetAttributes(
        Guid unitId, AttributeValuesRequest request, CancellationToken cancellationToken) =>
        Respond(await units.SetAttributesAsync(unitId, request.Values, cancellationToken, request.Version));

    [HttpPost("units/{unitId:guid}/spaces")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Add a bed or other space to a unit let by space")]
    public async Task<ActionResult<UnitResponse>> AddSpace(
        Guid unitId, UnitSpaceRequest request, CancellationToken cancellationToken) =>
        Respond(await units.AddSpaceAsync(unitId, request.Label, cancellationToken));

    [HttpPut("units/{unitId:guid}/spaces/{unitSpaceId:guid}/status")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Mark a space available, out of service or retired")]
    public async Task<ActionResult<UnitResponse>> SetSpaceStatus(
        Guid unitId, Guid unitSpaceId, OperationalStatusRequest request, CancellationToken cancellationToken) =>
        Respond(await units.SetSpaceStatusAsync(
            unitId, unitSpaceId, request.Status, cancellationToken, request.Version));
}
