using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Security;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

/// <summary>The same three endpoints for each kind of person. The permission on each class covers all of them.</summary>
[Tags("Invitations")]
public abstract class InvitationsController(IInvitationService invitations) : ApiController
{
    protected abstract InvitationKind Kind { get; }

    [HttpGet]
    [EndpointSummary("List invitations that are waiting for an answer")]
    public async Task<ActionResult<IReadOnlyList<InvitationResponse>>> List(
        bool includeVoided, CancellationToken cancellationToken) =>
        Ok(await invitations.ListAsync(Kind, includeVoided, cancellationToken));

    [HttpPost]
    [EndpointSummary("Invite someone by email or text. They set up their own account")]
    [ProducesResponseType<InvitationResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<InvitationResponse>> Invite(
        InvitationRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await invitations.InviteAsync(Kind, request, cancellationToken), nameof(List), _ => new { });

    [HttpPost("{invitationId:guid}/void")]
    [EndpointSummary("Void an invitation, so its link stops working")]
    public async Task<ActionResult<InvitationResponse>> Void(
        Guid invitationId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await invitations.VoidAsync(Kind, invitationId, request.Reason, cancellationToken));
}

[Route("api/v1/organizations/invitations")]
[Authorize(SecuritySetup.PlatformTeam)]
public sealed class ClientInvitationsController(IInvitationService invitations) : InvitationsController(invitations)
{
    protected override InvitationKind Kind => InvitationKind.Client;
}

[Route("api/v1/users/invitations")]
[Authorize(Permissions.UsersManage)]
public sealed class StaffInvitationsController(IInvitationService invitations) : InvitationsController(invitations)
{
    protected override InvitationKind Kind => InvitationKind.Staff;
}

[Route("api/v1/platform-team/invitations")]
[Authorize(SecuritySetup.SuperAdminOnly)]
public sealed class TeamInvitationsController(IInvitationService invitations) : InvitationsController(invitations)
{
    protected override InvitationKind Kind => InvitationKind.TeamMember;
}

/// <summary>For the person who received the message. The token in it is what lets them in.</summary>
[Route("api/v1/invitations")]
[Tags("Invitations")]
[AllowAnonymous]
public sealed class ReceivedInvitationsController(IInvitationService invitations) : ApiController
{
    [HttpPost("find")]
    [EndpointSummary("Show an invitation and which details it needs")]
    public async Task<ActionResult<InvitationDetails>> Find(
        InvitationTokenRequest request, CancellationToken cancellationToken) =>
        Respond(await invitations.FindAsync(request.Token, cancellationToken));

    [HttpPost("accept")]
    [EndpointSummary("Accept an invitation, then sign in as usual")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> Accept(
        AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        var result = await invitations.AcceptAsync(request, cancellationToken);
        return result.IsSuccess ? NoContent() : Failure(result.Error);
    }
}
