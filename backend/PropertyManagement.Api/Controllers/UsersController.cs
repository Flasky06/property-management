using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/users")]
[Tags("Users and roles")]
[Authorize(Permissions.UsersManage)]
public sealed class UsersController(IUserService users) : ApiController
{
    [HttpGet]
    [EndpointSummary("List the organization's users")]
    public async Task<ActionResult<IReadOnlyList<UserResponse>>> List(
        CancellationToken cancellationToken) =>
        Ok(await users.ListAsync(cancellationToken));

    [HttpPost]
    [EndpointSummary("Add a user with a temporary password")]
    [ProducesResponseType<AddedUserResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<AddedUserResponse>> Add(
        NewUserRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await users.AddAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPut("{userId:guid}/roles")]
    [EndpointSummary("Replace a user's roles")]
    public async Task<ActionResult<UserResponse>> SetRoles(
        Guid userId, UserRolesRequest request, CancellationToken cancellationToken) =>
        Respond(await users.SetRolesAsync(userId, request, cancellationToken));

    [HttpPost("{userId:guid}/activate")]
    [EndpointSummary("Give a user access to this organization again")]
    public async Task<ActionResult<UserResponse>> Activate(
        Guid userId, CancellationToken cancellationToken) =>
        Respond(await users.SetActiveAsync(userId, isActive: true, cancellationToken));

    [HttpPost("{userId:guid}/deactivate")]
    [EndpointSummary("Stop a user's access to this organization at once")]
    public async Task<ActionResult<UserResponse>> Deactivate(
        Guid userId, CancellationToken cancellationToken) =>
        Respond(await users.SetActiveAsync(userId, isActive: false, cancellationToken));

    [HttpPost("{userId:guid}/reset-password")]
    [EndpointSummary("Set a temporary password for a user who cannot sign in")]
    public async Task<ActionResult<UserResponse>> ResetPassword(
        Guid userId, ResetPasswordRequest request, CancellationToken cancellationToken) =>
        Respond(await users.ResetPasswordAsync(userId, request.NewPassword, cancellationToken));
}
