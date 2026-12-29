using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[Route("api/v1/organization-settings")]
[Tags("Setup")]
[Authorize(Permissions.PropertiesView)]
public sealed class OrganizationSettingsController(IOrganizationSettingsService settings) : ApiController
{
    [HttpGet]
    [EndpointSummary("Show your organization's settings, such as its currency")]
    public async Task<ActionResult<OrganizationSettingsResponse>> Get(
        CancellationToken cancellationToken) =>
        await settings.GetAsync(cancellationToken);

    [HttpPut]
    [Authorize(Permissions.SettingsManage)]
    [EndpointSummary("Change the currency used for new prices. Saved prices do not change")]
    public async Task<ActionResult<OrganizationSettingsResponse>> Update(
        OrganizationSettingsRequest request, CancellationToken cancellationToken) =>
        Respond(await settings.UpdateAsync(request, cancellationToken));
}
