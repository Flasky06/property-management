using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/attribute-definitions")]
[Tags("Setup")]
[Authorize(Permissions.PropertiesView)]
public sealed class AttributeDefinitionsController(IAttributeDefinitionService definitions) : ApiController
{
    [HttpGet]
    [EndpointSummary("List the details recorded about units")]
    public async Task<ActionResult<IReadOnlyList<AttributeDefinitionResponse>>> List(
        CancellationToken cancellationToken) =>
        Ok(await definitions.ListAsync(cancellationToken));

    [HttpPost]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Add an attribute")]
    [ProducesResponseType<AttributeDefinitionResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<AttributeDefinitionResponse>> Create(
        AttributeDefinitionRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await definitions.CreateAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPut("{attributeDefinitionId:guid}")]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Rename an attribute or change its unit of measure")]
    public async Task<ActionResult<AttributeDefinitionResponse>> Rename(
        Guid attributeDefinitionId, RenameAttributeRequest request, CancellationToken cancellationToken) =>
        Respond(await definitions.RenameAsync(attributeDefinitionId, request, cancellationToken));
}
