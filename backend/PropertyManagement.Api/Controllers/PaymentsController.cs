using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/payments")]
[Tags("Payments")]
[Authorize(Permissions.BillingView)]
public sealed class PaymentsController(IPaymentService payments) : ApiController
{
    [HttpGet]
    [EndpointSummary("List payments by property, lease, tenant, method, transaction code or date, newest first")]
    public async Task<ActionResult<Page<PaymentResponse>>> Search(
        [FromQuery] PaymentSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await payments.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{paymentId:guid}")]
    [EndpointSummary("Show a payment and the invoices it settled")]
    public async Task<ActionResult<PaymentResponse>> Get(
        Guid paymentId, CancellationToken cancellationToken) =>
        Respond(await payments.GetAsync(paymentId, cancellationToken));

    [HttpPost("/api/v1/leases/{leaseId:guid}/payments")]
    [SafeToRetry]
    [Authorize(Permissions.BillingManage)]
    [EndpointSummary("Record money received. It settles the oldest charge first, and the rest waits for the next invoice")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<PaymentResponse>> Create(
        Guid leaseId, PaymentRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await payments.CreateAsync(leaseId, request, cancellationToken),
            nameof(Get), payment => new { paymentId = payment.Id });

    [HttpPost("{paymentId:guid}/void")]
    [Authorize(Permissions.BillingManage)]
    [EndpointSummary("Void a payment that was a mistake or did not go through. What it had settled is owed again")]
    public async Task<ActionResult<PaymentResponse>> Void(
        Guid paymentId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await payments.VoidAsync(paymentId, request.Reason, cancellationToken));
}
