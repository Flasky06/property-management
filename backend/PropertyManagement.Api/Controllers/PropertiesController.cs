using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/properties")]
[Tags("Properties")]
[Authorize(Permissions.PropertiesView)]
public sealed class PropertiesController(IPropertyService properties) : ApiController
{
    [HttpGet]
    [EndpointSummary("Search properties")]
    public async Task<ActionResult<Page<PropertyResponse>>> Search(
        string? text, bool includeArchived, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await properties.SearchAsync(
            new PropertySearch(text, includeArchived), new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{propertyId:guid}")]
    [EndpointSummary("Get one property")]
    public async Task<ActionResult<PropertyResponse>> Get(
        Guid propertyId, CancellationToken cancellationToken) =>
        Respond(await properties.GetAsync(propertyId, cancellationToken));

    [HttpPost]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Add a property")]
    [ProducesResponseType<PropertyResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<PropertyResponse>> Create(
        PropertyRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await properties.CreateAsync(request, cancellationToken),
            nameof(Get), property => new { propertyId = property.Id });

    [HttpPut("{propertyId:guid}")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Update a property")]
    public async Task<ActionResult<PropertyResponse>> Update(
        Guid propertyId, PropertyRequest request, CancellationToken cancellationToken) =>
        Respond(await properties.UpdateAsync(propertyId, request, cancellationToken));

    [HttpPost("{propertyId:guid}/archive")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Archive a property with no open leases")]
    public async Task<ActionResult<PropertyResponse>> Archive(
        Guid propertyId, CancellationToken cancellationToken) =>
        Respond(await properties.ArchiveAsync(propertyId, cancellationToken));

    [HttpPost("{propertyId:guid}/restore")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Restore an archived property")]
    public async Task<ActionResult<PropertyResponse>> Restore(
        Guid propertyId, CancellationToken cancellationToken) =>
        Respond(await properties.RestoreAsync(propertyId, cancellationToken));
}
