using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/payment-methods")]
[Tags("Setup")]
[Authorize(Permissions.PropertiesView)]
public sealed class PaymentMethodsController(IPaymentMethodService methods) : ApiController
{
    [HttpGet]
    [EndpointSummary("List the ways tenants can pay, such as M-Pesa, bank transfer and cash")]
    public async Task<ActionResult<IReadOnlyList<PaymentMethodResponse>>> List(
        CancellationToken cancellationToken) =>
        Ok(await methods.ListAsync(cancellationToken));

    [HttpPost]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Add a payment method")]
    [ProducesResponseType<PaymentMethodResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<PaymentMethodResponse>> Create(
        NewPaymentMethodRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await methods.CreateAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPut("{paymentMethodId:guid}")]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Change a payment method or turn it off")]
    public async Task<ActionResult<PaymentMethodResponse>> Update(
        Guid paymentMethodId, PaymentMethodRequest request, CancellationToken cancellationToken) =>
        Respond(await methods.UpdateAsync(paymentMethodId, request, cancellationToken));
}
