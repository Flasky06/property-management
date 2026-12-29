using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/unit-kinds")]
[Tags("Setup")]
[Authorize(Permissions.PropertiesView)]
public sealed class UnitKindsController(IUnitKindService unitKinds) : ApiController
{
    [HttpGet]
    [EndpointSummary("List unit kinds, such as bedsitter, shop and office")]
    public async Task<ActionResult<IReadOnlyList<UnitKindResponse>>> List(
        CancellationToken cancellationToken) =>
        Ok(await unitKinds.ListAsync(cancellationToken));

    [HttpPost]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Add a unit kind")]
    [ProducesResponseType<UnitKindResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<UnitKindResponse>> Create(
        UnitKindRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await unitKinds.CreateAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPut("{unitKindId:guid}/name")]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Rename a unit kind")]
    public async Task<ActionResult<UnitKindResponse>> Rename(
        Guid unitKindId, RenameRequest request, CancellationToken cancellationToken) =>
        Respond(await unitKinds.RenameAsync(unitKindId, request.Name, cancellationToken, request.Version));
}
