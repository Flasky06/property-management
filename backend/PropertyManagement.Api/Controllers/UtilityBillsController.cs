using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1")]
[Tags("Utility bills")]
[Authorize(Permissions.PropertiesView)]
public sealed class UtilityBillsController(IUtilityBillService bills) : ApiController
{
    [HttpGet("utility-bills")]
    [EndpointSummary("List utility bills by property, unit, charge or month, newest month first")]
    public async Task<ActionResult<Page<UtilityBillResponse>>> Search(
        [FromQuery] UtilityBillSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await bills.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);

    [HttpPost("units/{unitId:guid}/utility-bills")]
    [SafeToRetry]
    [Authorize(Permissions.UtilitiesManage)]
    [EndpointSummary("Bill a unit for a month: with a meter reading for water or electricity, without one for a set amount. It goes on the tenant's next invoice")]
    [ProducesResponseType<UtilityBillResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<UtilityBillResponse>> Create(
        Guid unitId, UtilityBillRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await bills.CreateAsync(unitId, request, cancellationToken),
            nameof(Search), bill => new { unitId = bill.UnitId });

    [HttpPost("utility-bills/{billId:guid}/void")]
    [Authorize(Permissions.UtilitiesManage)]
    [EndpointSummary("Void a wrong bill, so the right one can be entered")]
    public async Task<ActionResult<UtilityBillResponse>> Void(
        Guid billId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await bills.VoidAsync(billId, request.Reason, cancellationToken));
}
