using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/platform-overview")]
[Tags("Platform")]
[Authorize(SecuritySetup.SuperAdminOnly)]
public sealed class PlatformOverviewController(IPlatformOverviewService overview) : ApiController
{
    [HttpGet]
    [EndpointSummary("Count clients, users, properties and rooms, in total and for each client")]
    public async Task<ActionResult<PlatformOverview>> Get(
        CancellationToken cancellationToken) =>
        await overview.GetAsync(cancellationToken);

    [HttpGet("clients/{organizationId:int}/properties")]
    [EndpointSummary("List a client's properties and the number of rooms in each")]
    public async Task<ActionResult<IReadOnlyList<PropertyOverview>>> ListProperties(
        int organizationId, CancellationToken cancellationToken) =>
        Respond(await overview.ListPropertiesAsync(organizationId, cancellationToken));
}
