using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/platform-invoices")]
[Tags("Platform")]
[Authorize(SecuritySetup.SuperAdminOnly)]
public sealed class PlatformInvoicesController(IPlatformInvoiceService invoices) : ApiController
{
    [HttpGet]
    [EndpointSummary("List invoices to clients, newest first")]
    public async Task<ActionResult<Page<PlatformInvoiceResponse>>> Search(
        [FromQuery] PlatformInvoiceSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await invoices.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{invoiceId:guid}")]
    [EndpointSummary("Show an invoice")]
    public async Task<ActionResult<PlatformInvoiceResponse>> Get(
        Guid invoiceId, CancellationToken cancellationToken) =>
        Respond(await invoices.GetAsync(invoiceId, cancellationToken));

    [HttpPost]
    [SafeToRetry]
    [EndpointSummary("Prepare an invoice for a client. It is not sent yet")]
    [ProducesResponseType<PlatformInvoiceResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<PlatformInvoiceResponse>> Create(
        PlatformInvoiceRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await invoices.CreateAsync(request, cancellationToken),
            nameof(Get), invoice => new { invoiceId = invoice.Id });

    [HttpPost("{invoiceId:guid}/send")]
    [EndpointSummary("Send an invoice to the client's administrators. It cannot be changed afterwards")]
    public async Task<ActionResult<PlatformInvoiceResponse>> Send(
        Guid invoiceId, CancellationToken cancellationToken) =>
        Respond(await invoices.SendAsync(invoiceId, cancellationToken));

    [HttpPost("{invoiceId:guid}/paid")]
    [EndpointSummary("Record that the client has paid")]
    public async Task<ActionResult<PlatformInvoiceResponse>> MarkPaid(
        Guid invoiceId, PlatformInvoicePaidRequest request, CancellationToken cancellationToken) =>
        Respond(await invoices.MarkPaidAsync(invoiceId, request.PaidOn, cancellationToken));

    [HttpPost("{invoiceId:guid}/void")]
    [EndpointSummary("Void an invoice that has not been paid. It is kept, with the reason")]
    public async Task<ActionResult<PlatformInvoiceResponse>> Void(
        Guid invoiceId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await invoices.VoidAsync(invoiceId, request.Reason, cancellationToken));
}
