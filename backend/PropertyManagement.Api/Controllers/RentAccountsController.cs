using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1")]
[Tags("Arrears and history")]
[Authorize(Permissions.BillingView)]
public sealed class RentAccountsController(IRentAccountService accounts) : ApiController
{
    [HttpGet("arrears")]
    [EndpointSummary("Who owes rent past its due day, the longest first, with the total")]
    public async Task<ActionResult<ArrearsResponse>> GetArrears(
        Guid? propertyId, int? page, int? pageSize, CancellationToken cancellationToken) =>
        Respond(await accounts.FindArrearsAsync(propertyId, new PageRequest(page, pageSize), cancellationToken));

    [HttpGet("leases/{leaseId:guid}/account")]
    [EndpointSummary("What a lease was charged, paid and owes, in total and by month")]
    public async Task<ActionResult<RentAccountResponse>> GetForLease(
        Guid leaseId, CancellationToken cancellationToken) =>
        Respond(await accounts.GetForLeaseAsync(leaseId, cancellationToken));

    [HttpGet("units/{unitId:guid}/history")]
    [EndpointSummary("Who was in a room each month, what they were charged and how they paid")]
    public async Task<ActionResult<IReadOnlyList<RentMonth>>> GetForUnit(
        Guid unitId, CancellationToken cancellationToken) =>
        Respond(await accounts.GetForUnitAsync(unitId, cancellationToken));

    [HttpGet("parties/{partyId:guid}/history")]
    [EndpointSummary("Every room a tenant has had, what they were charged and how they paid")]
    public async Task<ActionResult<IReadOnlyList<RentMonth>>> GetForTenant(
        Guid partyId, CancellationToken cancellationToken) =>
        Respond(await accounts.GetForTenantAsync(partyId, cancellationToken));
}
