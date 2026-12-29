using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Models;

namespace PropertyManagement.Controllers;

[Route("api/v1/countries")]
[Tags("Setup")]
[Authorize(Permissions.PropertiesView)]
public sealed class CountriesController : ApiController
{
    [HttpGet]
    [EndpointSummary("List countries, for choosing a nationality or a property's country")]
    public ActionResult<IReadOnlyList<Country>> List() => Ok(Countries.All);
}
