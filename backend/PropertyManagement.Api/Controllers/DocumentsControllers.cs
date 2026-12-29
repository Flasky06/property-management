using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Controllers;

/// <summary>
/// The same four endpoints for each kind of record. Reading needs the permission on the class. Uploading and
/// voiding are declared in each class, because each names its own permission.
/// </summary>
[Tags("Documents")]
public abstract class DocumentsController(IDocumentService documents) : ApiController
{
    /// <summary>Above the 10 MB file limit, because a file over that gets a clear message, but a request over this is cut off.</summary>
    protected const int MaxRequestBytes = 30 * 1024 * 1024;

    protected abstract DocumentOwner Owner { get; }

    [HttpGet]
    [EndpointSummary("List documents")]
    public async Task<ActionResult<IReadOnlyList<DocumentResponse>>> List(
        Guid ownerId, bool includeVoided, CancellationToken cancellationToken) =>
        Respond(await documents.ListAsync(Owner, ownerId, includeVoided, cancellationToken));

    [HttpGet("{documentId:guid}/file")]
    [EndpointSummary("Download a document")]
    [ProducesResponseType<FileStreamResult>(StatusCodes.Status200OK, "application/octet-stream")]
    public async Task<ActionResult> Download(
        Guid ownerId, Guid documentId, CancellationToken cancellationToken)
    {
        var result = await documents.OpenAsync(Owner, ownerId, documentId, cancellationToken);
        if (!result.IsSuccess)
        {
            return Failure(result.Error);
        }

        // Never shown inside the site, guessed to be another type, or left behind on a shared computer.
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
        return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
    }

    protected async Task<ActionResult<DocumentResponse>> UploadAsync(
        Guid ownerId, IFormFile file, string? description, CancellationToken cancellationToken)
    {
        await using var content = file.OpenReadStream();
        return RespondCreated(
            await documents.UploadAsync(
                Owner, ownerId, new DocumentUpload(file.FileName, content, description), cancellationToken),
            nameof(Download), document => new { ownerId, documentId = document.Id });
    }

    protected async Task<ActionResult<DocumentResponse>> VoidAsync(
        Guid ownerId, Guid documentId, VoidRequest request, CancellationToken cancellationToken) =>
        Respond(await documents.VoidAsync(Owner, ownerId, documentId, request.Reason, cancellationToken));
}

[Route("api/v1/parties/{ownerId:guid}/documents")]
[Authorize(Permissions.PartiesView)]
public sealed class PartyDocumentsController(IDocumentService documents) : DocumentsController(documents)
{
    protected override DocumentOwner Owner => DocumentOwner.Party;

    [HttpPost]
    [Authorize(Permissions.PartiesManage)]
    [RequestSizeLimit(MaxRequestBytes)]
    [EndpointSummary("Upload a PDF, JPG, PNG or Word file for a tenant, owner or other party")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    public Task<ActionResult<DocumentResponse>> Upload(
        Guid ownerId, IFormFile file, [FromForm] string? description, CancellationToken cancellationToken) =>
        UploadAsync(ownerId, file, description, cancellationToken);

    [HttpPost("{documentId:guid}/void")]
    [Authorize(Permissions.PartiesManage)]
    [EndpointSummary("Void a document. It is kept, with the reason")]
    public Task<ActionResult<DocumentResponse>> Void(
        Guid ownerId, Guid documentId, VoidRequest request, CancellationToken cancellationToken) =>
        VoidAsync(ownerId, documentId, request, cancellationToken);
}

[Route("api/v1/users/{ownerId:guid}/documents")]
[Authorize(Permissions.UsersManage)]
public sealed class UserDocumentsController(IDocumentService documents) : DocumentsController(documents)
{
    protected override DocumentOwner Owner => DocumentOwner.User;

    [HttpPost]
    [Authorize(Permissions.UsersManage)]
    [RequestSizeLimit(MaxRequestBytes)]
    [EndpointSummary("Upload a PDF, JPG, PNG or Word file for a user")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    public Task<ActionResult<DocumentResponse>> Upload(
        Guid ownerId, IFormFile file, [FromForm] string? description, CancellationToken cancellationToken) =>
        UploadAsync(ownerId, file, description, cancellationToken);

    [HttpPost("{documentId:guid}/void")]
    [Authorize(Permissions.UsersManage)]
    [EndpointSummary("Void a document. It is kept, with the reason")]
    public Task<ActionResult<DocumentResponse>> Void(
        Guid ownerId, Guid documentId, VoidRequest request, CancellationToken cancellationToken) =>
        VoidAsync(ownerId, documentId, request, cancellationToken);
}

[Route("api/v1/properties/{ownerId:guid}/documents")]
[Authorize(Permissions.PropertiesView)]
public sealed class PropertyDocumentsController(IDocumentService documents) : DocumentsController(documents)
{
    protected override DocumentOwner Owner => DocumentOwner.Property;

    [HttpPost]
    [Authorize(Permissions.PropertiesManage)]
    [RequestSizeLimit(MaxRequestBytes)]
    [EndpointSummary("Upload a PDF, JPG, PNG or Word file for a property")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    public Task<ActionResult<DocumentResponse>> Upload(
        Guid ownerId, IFormFile file, [FromForm] string? description, CancellationToken cancellationToken) =>
        UploadAsync(ownerId, file, description, cancellationToken);

    [HttpPost("{documentId:guid}/void")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Void a document. It is kept, with the reason")]
    public Task<ActionResult<DocumentResponse>> Void(
        Guid ownerId, Guid documentId, VoidRequest request, CancellationToken cancellationToken) =>
        VoidAsync(ownerId, documentId, request, cancellationToken);
}

[Route("api/v1/units/{ownerId:guid}/documents")]
[Authorize(Permissions.PropertiesView)]
public sealed class UnitDocumentsController(IDocumentService documents) : DocumentsController(documents)
{
    protected override DocumentOwner Owner => DocumentOwner.Unit;

    [HttpPost]
    [Authorize(Permissions.PropertiesManage)]
    [RequestSizeLimit(MaxRequestBytes)]
    [EndpointSummary("Upload a PDF, JPG, PNG or Word file for a unit, such as a room or shop")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    public Task<ActionResult<DocumentResponse>> Upload(
        Guid ownerId, IFormFile file, [FromForm] string? description, CancellationToken cancellationToken) =>
        UploadAsync(ownerId, file, description, cancellationToken);

    [HttpPost("{documentId:guid}/void")]
    [Authorize(Permissions.PropertiesManage)]
    [EndpointSummary("Void a document. It is kept, with the reason")]
    public Task<ActionResult<DocumentResponse>> Void(
        Guid ownerId, Guid documentId, VoidRequest request, CancellationToken cancellationToken) =>
        VoidAsync(ownerId, documentId, request, cancellationToken);
}

[Route("api/v1/leases/{ownerId:guid}/documents")]
[Authorize(Permissions.LeasesView)]
public sealed class LeaseDocumentsController(IDocumentService documents) : DocumentsController(documents)
{
    protected override DocumentOwner Owner => DocumentOwner.Lease;

    [HttpPost]
    [Authorize(Permissions.LeasesManage)]
    [RequestSizeLimit(MaxRequestBytes)]
    [EndpointSummary("Upload a PDF, JPG, PNG or Word file for a lease, such as the signed copy")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    public Task<ActionResult<DocumentResponse>> Upload(
        Guid ownerId, IFormFile file, [FromForm] string? description, CancellationToken cancellationToken) =>
        UploadAsync(ownerId, file, description, cancellationToken);

    [HttpPost("{documentId:guid}/void")]
    [Authorize(Permissions.LeasesManage)]
    [EndpointSummary("Void a document. It is kept, with the reason")]
    public Task<ActionResult<DocumentResponse>> Void(
        Guid ownerId, Guid documentId, VoidRequest request, CancellationToken cancellationToken) =>
        VoidAsync(ownerId, documentId, request, cancellationToken);
}

[Route("api/v1/payments/{ownerId:guid}/documents")]
[Authorize(Permissions.BillingView)]
public sealed class PaymentDocumentsController(IDocumentService documents) : DocumentsController(documents)
{
    protected override DocumentOwner Owner => DocumentOwner.Payment;

    [HttpPost]
    [Authorize(Permissions.BillingManage)]
    [RequestSizeLimit(MaxRequestBytes)]
    [EndpointSummary("Upload a PDF, JPG, PNG or Word file for a payment, such as the receipt or a screenshot")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    public Task<ActionResult<DocumentResponse>> Upload(
        Guid ownerId, IFormFile file, [FromForm] string? description, CancellationToken cancellationToken) =>
        UploadAsync(ownerId, file, description, cancellationToken);

    [HttpPost("{documentId:guid}/void")]
    [Authorize(Permissions.BillingManage)]
    [EndpointSummary("Void a document. It is kept, with the reason")]
    public Task<ActionResult<DocumentResponse>> Void(
        Guid ownerId, Guid documentId, VoidRequest request, CancellationToken cancellationToken) =>
        VoidAsync(ownerId, documentId, request, cancellationToken);
}
