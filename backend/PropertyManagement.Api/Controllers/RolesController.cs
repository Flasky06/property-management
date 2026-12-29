using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/roles")]
[Tags("Users and roles")]
[Authorize(Permissions.UsersManage)]
public sealed class RolesController(IRoleService roles) : ApiController
{
    [HttpGet]
    [EndpointSummary("List roles and what each allows")]
    public async Task<ActionResult<IReadOnlyList<RoleResponse>>> List(
        CancellationToken cancellationToken) =>
        Ok(await roles.ListAsync(cancellationToken));

    [HttpGet("permissions")]
    [EndpointSummary("List every permission a role can have")]
    public ActionResult<IReadOnlyList<string>> ListPermissions() => Ok(Permissions.All);

    [HttpPost]
    [EndpointSummary("Add a role")]
    [ProducesResponseType<RoleResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<RoleResponse>> Create(
        RoleRequest request, CancellationToken cancellationToken) =>
        RespondCreated(await roles.CreateAsync(request, cancellationToken), nameof(List), _ => new { });

    [HttpPut("{roleId:guid}")]
    [EndpointSummary("Change a role. Everyone who has it is affected at once")]
    public async Task<ActionResult<RoleResponse>> Update(
        Guid roleId, RoleRequest request, CancellationToken cancellationToken) =>
        Respond(await roles.UpdateAsync(roleId, request, cancellationToken));
}
