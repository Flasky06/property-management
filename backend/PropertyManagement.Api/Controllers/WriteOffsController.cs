using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/write-offs")]
[Tags("Write-offs")]
[Authorize(Permissions.BillingView)]
public sealed class WriteOffsController(IWriteOffService writeOffs) : ApiController
{
    [HttpGet]
    [EndpointSummary("List what was written off, by property, lease, tenant or date, newest first")]
    public async Task<ActionResult<Page<WriteOffResponse>>> Search(
        [FromQuery] WriteOffSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await writeOffs.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{writeOffId:guid}")]
    [EndpointSummary("Show a write-off and the invoices it is about")]
    public async Task<ActionResult<WriteOffResponse>> Get(
        Guid writeOffId, CancellationToken cancellationToken) =>
        Respond(await writeOffs.GetAsync(writeOffId, cancellationToken));

    [HttpPost("/api/v1/leases/{leaseId:guid}/write-offs")]
    [SafeToRetry]
    [Authorize(Permissions.BillingWriteOff)]
    [EndpointSummary("Write off some or all of what a tenant owes, from one invoice or from the oldest")]
    [ProducesResponseType<WriteOffResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<WriteOffResponse>> Create(
        Guid leaseId, WriteOffRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await writeOffs.CreateAsync(leaseId, request, cancellationToken),
            nameof(Get), writeOff => new { writeOffId = writeOff.Id });

    [HttpPost("{writeOffId:guid}/void")]
    [Authorize(Permissions.BillingWriteOff)]
    [EndpointSummary("Void a write-off, for a mistake or because the tenant paid after all. The amount is owed again")]
    public async Task<ActionResult<WriteOffResponse>> Void(
        Guid writeOffId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await writeOffs.VoidAsync(writeOffId, request.Reason, cancellationToken));
}
