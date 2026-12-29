using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/platform-team")]
[Tags("Platform")]
[Authorize(SecuritySetup.SuperAdminOnly)]
public sealed class PlatformTeamController(IPlatformTeamService team) : ApiController
{
    [HttpGet]
    [EndpointSummary("List the people who can onboard clients")]
    public async Task<ActionResult<IReadOnlyList<TeamMemberResponse>>> List(
        bool includeVoided, CancellationToken cancellationToken) =>
        Ok(await team.ListAsync(includeVoided, cancellationToken));

    [HttpPost]
    [EndpointSummary("Add a team member with a temporary password")]
    [ProducesResponseType<TeamMemberResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<TeamMemberResponse>> Add(
        NewTeamMemberRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await team.AddAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPost("{userId:guid}/void")]
    [EndpointSummary("Take someone off the team at once. A record of it is kept")]
    public async Task<ActionResult<TeamMemberResponse>> Void(
        Guid userId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await team.VoidAsync(userId, request.Reason, cancellationToken));

    [HttpPost("{userId:guid}/reset-password")]
    [EndpointSummary("Set a temporary password for a team member who cannot sign in")]
    public async Task<ActionResult<TeamMemberResponse>> ResetPassword(
        Guid userId, ResetPasswordRequest request, CancellationToken cancellationToken) =>
        Respond(await team.ResetPasswordAsync(userId, request.NewPassword, cancellationToken));
}
