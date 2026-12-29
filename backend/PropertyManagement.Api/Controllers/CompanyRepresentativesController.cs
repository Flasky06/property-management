using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/parties/companies/{companyId:guid}/representatives")]
[Tags("Company representatives")]
[Authorize(Permissions.PartiesView)]
public sealed class CompanyRepresentativesController(ICompanyRepresentativeService representatives) : ApiController
{
    [HttpGet]
    [EndpointSummary("List people who can act for the company. Use onDay for those with authority on one day")]
    public async Task<ActionResult<IReadOnlyList<RepresentativeResponse>>> List(
        Guid companyId, DateOnly? onDay, CancellationToken cancellationToken) =>
        Respond(await representatives.ListAsync(companyId, onDay, cancellationToken));

    [HttpPost]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Authorize a person to act for the company")]
    [ProducesResponseType<RepresentativeResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<RepresentativeResponse>> Authorize(
        Guid companyId, RepresentativeRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await representatives.AuthorizeAsync(companyId, request, cancellationToken),
            nameof(List), _ => new { companyId });

    [HttpPost("{representativeId:guid}/end")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("End a person's authority")]
    public async Task<ActionResult<RepresentativeResponse>> End(
        Guid companyId, Guid representativeId, EndRequest request, CancellationToken cancellationToken) =>
        Respond(await representatives.EndAsync(companyId, representativeId, request.LastDay, cancellationToken));
}
