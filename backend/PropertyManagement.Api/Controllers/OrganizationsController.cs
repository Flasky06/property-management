using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/organizations")]
[Tags("Platform")]
[Authorize(SecuritySetup.PlatformTeam)]
public sealed class OrganizationsController(IOrganizationService organizations) : ApiController
{
    [HttpGet]
    [EndpointSummary("List clients: landlords, agencies and property managers")]
    public async Task<ActionResult<IReadOnlyList<OrganizationResponse>>> List(
        CancellationToken cancellationToken) =>
        Ok(await organizations.ListAsync(cancellationToken));

    [HttpPost]
    [EndpointSummary("Onboard a client with its first administrator, who then adds their own staff")]
    [ProducesResponseType<OrganizationResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<OrganizationResponse>> Create(
        NewOrganizationRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await organizations.CreateAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPost("{organizationId:int}/suspend")]
    [Authorize(SecuritySetup.SuperAdminOnly)]
    [EndpointSummary("Stop all of an organization's users at once")]
    public async Task<ActionResult<OrganizationResponse>> Suspend(
        int organizationId, CancellationToken cancellationToken) =>
        Respond(await organizations.SetActiveAsync(organizationId, isActive: false, cancellationToken));

    [HttpPost("{organizationId:int}/reactivate")]
    [Authorize(SecuritySetup.SuperAdminOnly)]
    [EndpointSummary("Give a suspended organization its access back")]
    public async Task<ActionResult<OrganizationResponse>> Reactivate(
        int organizationId, CancellationToken cancellationToken) =>
        Respond(await organizations.SetActiveAsync(organizationId, isActive: true, cancellationToken));
}
