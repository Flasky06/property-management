using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/invoices")]
[Tags("Invoices")]
[Authorize(Permissions.BillingView)]
public sealed class InvoicesController(IInvoiceService invoices) : ApiController
{
    [HttpGet]
    [EndpointSummary("List invoices by property, lease, tenant or month, newest first")]
    public async Task<ActionResult<Page<InvoiceSummary>>> Search(
        [FromQuery] InvoiceSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await invoices.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{invoiceId:guid}")]
    [EndpointSummary("Show an invoice, with its lines and the payments that settled it")]
    public async Task<ActionResult<InvoiceResponse>> Get(
        Guid invoiceId, CancellationToken cancellationToken) =>
        Respond(await invoices.GetAsync(invoiceId, cancellationToken));

    [HttpPost("run")]
    [SafeToRetry]
    [Authorize(Permissions.BillingManage)]
    [EndpointSummary("Make the invoices of a month for every lease, or for one property. Safe to run again")]
    public async Task<ActionResult<InvoiceRunResponse>> Run(
        InvoiceRunRequest request, CancellationToken cancellationToken) =>
        Respond(await invoices.RunAsync(request, cancellationToken));

    [HttpPost("/api/v1/leases/{leaseId:guid}/invoices")]
    [SafeToRetry]
    [Authorize(Permissions.BillingManage)]
    [EndpointSummary("Make the invoice of a month for one lease")]
    [ProducesResponseType<InvoiceResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<InvoiceResponse>> Create(
        Guid leaseId, InvoiceRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await invoices.CreateAsync(leaseId, request, cancellationToken),
            nameof(Get), invoice => new { invoiceId = invoice.Id });

    [HttpPost("{invoiceId:guid}/void")]
    [Authorize(Permissions.BillingManage)]
    [EndpointSummary("Void a wrong invoice, so the right one can be made. Payments are kept")]
    public async Task<ActionResult<InvoiceResponse>> Void(
        Guid invoiceId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await invoices.VoidAsync(invoiceId, request.Reason, cancellationToken));
}
