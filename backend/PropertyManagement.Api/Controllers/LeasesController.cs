using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/leases")]
[Tags("Leases")]
[Authorize(Permissions.LeasesView)]
public sealed class LeasesController(ILeaseService leases, IOccupancyService occupancy) : ApiController
{
    [HttpGet]
    [EndpointSummary("List leases by property, room, tenant or status. With a room or tenant, this is its history")]
    public async Task<ActionResult<Page<LeaseSummary>>> Search(
        [FromQuery] LeaseSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await leases.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{leaseId:guid}")]
    [EndpointSummary("Show a lease, with every version of its terms")]
    public async Task<ActionResult<LeaseResponse>> Get(
        Guid leaseId, CancellationToken cancellationToken) =>
        Respond(await leases.GetAsync(leaseId, cancellationToken));

    [HttpGet("/api/v1/properties/{propertyId:guid}/occupancy")]
    [EndpointSummary("Which rooms and beds are occupied or empty, today or on another day")]
    public async Task<ActionResult<OccupancyResponse>> GetOccupancy(
        Guid propertyId, DateOnly? onDay, CancellationToken cancellationToken) =>
        Respond(await occupancy.GetAsync(propertyId, onDay, cancellationToken));

    [HttpPost]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Draft a lease. Charges come from the price list unless entered. It holds no room until it is recorded as signed")]
    [ProducesResponseType<LeaseResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<LeaseResponse>> Create(
        LeaseRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await leases.CreateAsync(request, cancellationToken),
            nameof(Get), lease => new { leaseId = lease.Id });

    [HttpPut("{leaseId:guid}")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Replace a draft")]
    public async Task<ActionResult<LeaseResponse>> Update(
        Guid leaseId, LeaseRequest request, CancellationToken cancellationToken) =>
        Respond(await leases.UpdateAsync(leaseId, request, cancellationToken));

    [HttpPost("{leaseId:guid}/signed")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Record that a lease was signed on paper. The terms are then fixed and the room is taken")]
    public async Task<ActionResult<LeaseResponse>> MarkSigned(
        Guid leaseId, SignLeaseRequest request, CancellationToken cancellationToken) =>
        Respond(await leases.MarkSignedAsync(leaseId, request.SignedOn, cancellationToken, request.Version));

    [HttpPost("{leaseId:guid}/changes")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Renew or change a signed lease from a day on. The old terms are kept")]
    public async Task<ActionResult<LeaseResponse>> Change(
        Guid leaseId, LeaseChangeRequest request, CancellationToken cancellationToken) =>
        Respond(await leases.ChangeAsync(leaseId, request, cancellationToken));

    [HttpPost("{leaseId:guid}/changes/void-latest")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Void the latest change before it starts")]
    public async Task<ActionResult<LeaseResponse>> VoidChange(
        Guid leaseId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await leases.VoidChangeAsync(leaseId, request.Reason, cancellationToken));

    [HttpPost("{leaseId:guid}/rent-increase")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Approve or decline the next rent increase in the contract")]
    public async Task<ActionResult<LeaseResponse>> DecideRentIncrease(
        Guid leaseId, RentIncreaseDecision decision, CancellationToken cancellationToken) =>
        Respond(await leases.DecideRentIncreaseAsync(leaseId, decision, cancellationToken));

    [HttpPost("{leaseId:guid}/end")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Set the tenant's last day, now or ahead of time. The room is free from the next day")]
    public async Task<ActionResult<LeaseResponse>> End(
        Guid leaseId, EndLeaseRequest request, CancellationToken cancellationToken) =>
        Respond(await leases.EndAsync(leaseId, request, cancellationToken));

    [HttpPost("{leaseId:guid}/continue")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Take back a last day that has not passed, because the tenant is staying")]
    public async Task<ActionResult<LeaseResponse>> Continue(
        Guid leaseId, CancellationToken cancellationToken) =>
        Respond(await leases.ContinueAsync(leaseId, cancellationToken));

    [HttpPost("{leaseId:guid}/void")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Void a lease that was entered by mistake. To record that a tenant left, end it instead")]
    public async Task<ActionResult<LeaseResponse>> Void(
        Guid leaseId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await leases.VoidAsync(leaseId, request.Reason, cancellationToken));
}
