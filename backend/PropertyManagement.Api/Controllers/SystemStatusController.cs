using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

[ApiController]
[Route("api/v1/system-status")]
[Tags("System")]
[AllowAnonymous]
public sealed class SystemStatusController(ISystemStatusService systemStatus) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("API version and server time")]
    public ActionResult<SystemStatusResponse> Get() => systemStatus.GetStatus();
}
