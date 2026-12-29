using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/charge-types")]
[Tags("Setup")]
[Authorize(Permissions.PropertiesView)]
public sealed class ChargeTypesController(IChargeTypeService chargeTypes) : ApiController
{
    [HttpGet]
    [EndpointSummary("List charges, such as rent, water, electricity, garbage collection and parking")]
    public async Task<ActionResult<IReadOnlyList<ChargeTypeResponse>>> List(
        CancellationToken cancellationToken) =>
        Ok(await chargeTypes.ListAsync(cancellationToken));

    [HttpPost]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Add a utility or other charge")]
    [ProducesResponseType<ChargeTypeResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ChargeTypeResponse>> Create(
        NewChargeTypeRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await chargeTypes.CreateAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPut("{chargeTypeId:guid}")]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Change how a charge works, or turn it off. Signed leases do not change")]
    public async Task<ActionResult<ChargeTypeResponse>> Update(
        Guid chargeTypeId, ChargeTypeRequest request, CancellationToken cancellationToken) =>
        Respond(await chargeTypes.UpdateAsync(chargeTypeId, request, cancellationToken));
}
