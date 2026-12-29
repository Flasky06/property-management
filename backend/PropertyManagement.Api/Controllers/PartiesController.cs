using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

/// <summary>Tenants, owners, guarantors and companies.</summary>
[Route("api/v1/parties")]
[Tags("Parties")]
[Authorize(Permissions.PartiesView)]
public sealed class PartiesController(IPartyService parties) : ApiController
{
    [HttpGet]
    [EndpointSummary("Search parties. Use role=Tenant for tenants only")]
    public async Task<ActionResult<Page<PartySummary>>> Search(
        string? text, PartyRole? role, bool includeArchived, int? page, int? pageSize,
        CancellationToken cancellationToken) =>
        await parties.SearchAsync(
            new PartySearch(text, role, includeArchived), new PageRequest(page, pageSize), cancellationToken);

    [HttpGet("{partyId:guid}")]
    [EndpointSummary("Get one party")]
    public async Task<ActionResult<PartyResponse>> Get(
        Guid partyId, CancellationToken cancellationToken) =>
        Respond(await parties.GetAsync(partyId, cancellationToken));

    [HttpPost("individuals")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Register a person")]
    [ProducesResponseType<PartyResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<PartyResponse>> RegisterIndividual(
        NewIndividualRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await parties.RegisterIndividualAsync(request, cancellationToken),
            nameof(Get), party => new { partyId = party.Id });

    [HttpPost("companies")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Register a company")]
    [ProducesResponseType<PartyResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<PartyResponse>> RegisterCompany(
        NewCompanyRequest request, CancellationToken cancellationToken) =>
        RespondCreated(
            await parties.RegisterCompanyAsync(request, cancellationToken),
            nameof(Get), party => new { partyId = party.Id });

    [HttpPut("individuals/{partyId:guid}")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Update a person")]
    public async Task<ActionResult<PartyResponse>> UpdateIndividual(
        Guid partyId, IndividualRequest request, CancellationToken cancellationToken) =>
        Respond(await parties.UpdateIndividualAsync(partyId, request, cancellationToken));

    [HttpPut("companies/{partyId:guid}")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Update a company")]
    public async Task<ActionResult<PartyResponse>> UpdateCompany(
        Guid partyId, CompanyRequest request, CancellationToken cancellationToken) =>
        Respond(await parties.UpdateCompanyAsync(partyId, request, cancellationToken));

    [HttpPut("{partyId:guid}/roles/{role}")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Give a party a role")]
    public async Task<ActionResult<PartyResponse>> AddRole(
        Guid partyId, PartyRole role, CancellationToken cancellationToken) =>
        Respond(await parties.AddRoleAsync(partyId, role, cancellationToken));

    [HttpPost("{partyId:guid}/roles/{role}/void")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Take a role away, unless it is in use. A record of it is kept")]
    public async Task<ActionResult<PartyResponse>> VoidRole(
        Guid partyId, PartyRole role, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await parties.VoidRoleAsync(partyId, role, request.Reason, cancellationToken));

    [HttpPost("{partyId:guid}/archive")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Archive a party that is no longer in use")]
    public async Task<ActionResult<PartyResponse>> Archive(
        Guid partyId, CancellationToken cancellationToken) =>
        Respond(await parties.ArchiveAsync(partyId, cancellationToken));

    [HttpPost("{partyId:guid}/restore")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Restore an archived party")]
    public async Task<ActionResult<PartyResponse>> Restore(
        Guid partyId, CancellationToken cancellationToken) =>
        Respond(await parties.RestoreAsync(partyId, cancellationToken));
}
