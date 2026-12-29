using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

/// <summary>Asking prices. They fill in new leases and never change a signed one.</summary>
[Route("api/v1")]
[Tags("List prices")]
[Authorize(Permissions.PropertiesView)]
public sealed class ListPricesController(IListPriceService prices) : ApiController
{
    [HttpGet("units/{unitId:guid}/prices")]
    [EndpointSummary("Prices that apply to a unit, today or on another day")]
    public async Task<ActionResult<IReadOnlyList<ListPriceResponse>>> GetForUnit(
        Guid unitId, DateOnly? onDay, CancellationToken cancellationToken) =>
        Respond(await prices.GetForUnitAsync(unitId, onDay, cancellationToken));

    [HttpPost("units/{unitId:guid}/prices")]
    [Authorize(Permissions.PricesManage)]
    [EndpointSummary("Set a price for one unit")]
    [ProducesResponseType<ListPriceResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ListPriceResponse>> SetForUnit(
        Guid unitId, ListPriceRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await prices.SetForUnitAsync(unitId, request, cancellationToken),
            nameof(ListForUnit), _ => new { unitId });

    [HttpGet("units/{unitId:guid}/price-history")]
    [EndpointSummary("A unit's own past, current, future and voided prices")]
    public async Task<ActionResult<IReadOnlyList<ListPriceResponse>>> ListForUnit(
        Guid unitId, CancellationToken cancellationToken) =>
        Respond(await prices.ListHistoryForUnitAsync(unitId, cancellationToken));

    [HttpPost("unit-categories/{unitCategoryId:guid}/prices")]
    [Authorize(Permissions.PricesManage)]
    [EndpointSummary("Set a price for every unit in a category")]
    [ProducesResponseType<ListPriceResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ListPriceResponse>> SetForCategory(
        Guid unitCategoryId, ListPriceRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await prices.SetForCategoryAsync(unitCategoryId, request, cancellationToken),
            nameof(ListForCategory), _ => new { unitCategoryId });

    [HttpGet("unit-categories/{unitCategoryId:guid}/price-history")]
    [EndpointSummary("A category's past, current, future and voided prices")]
    public async Task<ActionResult<IReadOnlyList<ListPriceResponse>>> ListForCategory(
        Guid unitCategoryId, CancellationToken cancellationToken) =>
        Respond(await prices.ListHistoryForCategoryAsync(unitCategoryId, cancellationToken));

    [HttpPost("list-prices/{listPriceId:guid}/end")]
    [Authorize(Permissions.PricesManage)]
    [EndpointSummary("End a price")]
    public async Task<ActionResult<ListPriceResponse>> End(
        Guid listPriceId, EndRequest request, CancellationToken cancellationToken) =>
        Respond(await prices.EndAsync(listPriceId, request.LastDay, cancellationToken));

    [HttpPost("list-prices/{listPriceId:guid}/void")]
    [Authorize(Permissions.PricesManage)]
    [EndpointSummary("Void a price that has not started. It stays in the history")]
    public async Task<ActionResult<ListPriceResponse>> Void(
        Guid listPriceId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await prices.VoidAsync(listPriceId, request.Reason, cancellationToken));
}
