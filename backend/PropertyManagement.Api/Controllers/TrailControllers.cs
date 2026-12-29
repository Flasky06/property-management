using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/trail")]
[Tags("User trail")]
[Authorize(Permissions.TrailView)]
public sealed class TrailController(ITrailService trail) : ApiController
{
    [HttpGet]
    [EndpointSummary("See who did what in your organization, newest first")]
    public async Task<ActionResult<Page<TrailEntryResponse>>> Search(
        [FromQuery] TrailSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await trail.SearchAsync(search, new PageRequest(page, pageSize), cancellationToken);
}

[Route("api/v1/platform-trail")]
[Tags("Platform")]
[Authorize(SecuritySetup.SuperAdminOnly)]
public sealed class PlatformTrailController(ITrailService trail) : ApiController
{
    [HttpGet]
    [EndpointSummary("See who did what to run the platform, newest first")]
    public async Task<ActionResult<Page<TrailEntryResponse>>> Search(
        [FromQuery] TrailSearch search, int? page, int? pageSize, CancellationToken cancellationToken) =>
        await trail.SearchPlatformAsync(search, new PageRequest(page, pageSize), cancellationToken);
}
