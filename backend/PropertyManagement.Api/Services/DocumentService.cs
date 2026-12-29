using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>
/// Files belonging to a person or company, user, property, unit, lease or payment. Every call names the owner, because the
/// permission that was checked was for that kind of owner.
/// </summary>
public interface IDocumentService
{
    Task<Result<IReadOnlyList<DocumentResponse>>> ListAsync(
        DocumentOwner ownerType, Guid ownerId, bool includeVoided, CancellationToken cancellationToken);

    /// <param name="upload">Its content must be seekable.</param>
    Task<Result<DocumentResponse>> UploadAsync(
        DocumentOwner ownerType, Guid ownerId, DocumentUpload upload, CancellationToken cancellationToken);

    Task<Result<DocumentFile>> OpenAsync(DocumentOwner ownerType, Guid ownerId, Guid documentId, CancellationToken cancellationToken);

    /// <summary>Takes the document out of the list. The file is kept and can still be opened.</summary>
    Task<Result<DocumentResponse>> VoidAsync(
        DocumentOwner ownerType, Guid ownerId, Guid documentId, string? reason, CancellationToken cancellationToken);
}

public sealed class DocumentService(
    IDocumentRepository documents,
    IFileStore files,
    IPartyRepository parties,
    IMembershipRepository memberships,
    IPropertyRepository properties,
    IUnitRepository units,
    ILeaseRepository leases,
    IPaymentRepository payments,
    ICurrentUser currentUser,
    ICurrentOrganization organization,
    Voiding voiding,
    TimeProvider clock) : IDocumentService
{
    private const int MaxMegabytes = 10;

    private static readonly Error NotFound = Error.NotFound("document.not_found", "This document was not found.");

    private static readonly Error OwnerNotFound = Error.NotFound("document.owner_not_found", "The record for this document was not found.");

    public async Task<Result<IReadOnlyList<DocumentResponse>>> ListAsync(
        DocumentOwner ownerType, Guid ownerId, bool includeVoided, CancellationToken cancellationToken)
    {
        if (!await OwnerExistsAsync(ownerType, ownerId, cancellationToken))
        {
            return OwnerNotFound;
        }

        return (await documents.ListAsync(ownerType, ownerId, cancellationToken))
            .Where(document => includeVoided || document.Voided is null)
            .Select(DocumentResponse.From)
            .ToList();
    }

    public async Task<Result<DocumentResponse>> UploadAsync(
        DocumentOwner ownerType, Guid ownerId, DocumentUpload upload, CancellationToken cancellationToken)
    {
        if (!await OwnerExistsAsync(ownerType, ownerId, cancellationToken))
        {
            return OwnerNotFound;
        }

        var check = new Validation();
        var fileName = check.Required("File", CleanName(upload.FileName), 200);
        var description = check.Optional(nameof(upload.Description), upload.Description, 200);
        string? contentType = null;
        if (upload.Content.Length > MaxMegabytes * 1024 * 1024)
        {
            check.Add("File", $"The file can be at most {MaxMegabytes} MB.");
        }
        else
        {
            contentType = FileTypes.Detect(fileName, upload.Content);
            check.Check(contentType is not null, "File", FileTypes.Allowed);
        }

        if (check.Failed)
        {
            return check.ToError();
        }

        var document = new Document
        {
            OrganizationId = organization.Id,
            OwnerType = ownerType,
            OwnerId = ownerId,
            FileName = fileName,
            ContentType = contentType!,
            SizeBytes = upload.Content.Length,
            Description = description,
            UploadedByUserId = currentUser.Id,
            UploadedAt = clock.GetUtcNow(),
        };
        await files.SaveAsync(document, upload.Content, cancellationToken);
        await documents.SaveAsync(document, cancellationToken);
        return DocumentResponse.From(document);
    }

    public async Task<Result<DocumentFile>> OpenAsync(
        DocumentOwner ownerType, Guid ownerId, Guid documentId, CancellationToken cancellationToken) =>
        await FindAsync(ownerType, ownerId, documentId, cancellationToken) is { } document
            ? new DocumentFile(document.FileName, document.ContentType, await files.OpenAsync(document, cancellationToken))
            : NotFound;

    public async Task<Result<DocumentResponse>> VoidAsync(
        DocumentOwner ownerType, Guid ownerId, Guid documentId, string? reason, CancellationToken cancellationToken)
    {
        if (await FindAsync(ownerType, ownerId, documentId, cancellationToken) is not { } document)
        {
            return NotFound;
        }

        if (document.Voided is not null)
        {
            return Error.Conflict("document.already_voided", "This document is already void.");
        }

        if (voiding.Apply(document, reason) is { } problem)
        {
            return problem;
        }

        await documents.SaveAsync(document, cancellationToken);
        return DocumentResponse.From(document);
    }

    /// <summary>A document is found only through its own owner, so access to properties never opens a tenant's ID.</summary>
    private async Task<Document?> FindAsync(DocumentOwner ownerType, Guid ownerId, Guid documentId, CancellationToken cancellationToken) =>
        await documents.FindAsync(documentId, cancellationToken) is { } document
        && document.OwnerType == ownerType
        && document.OwnerId == ownerId
            ? document
            : null;

    private async Task<bool> OwnerExistsAsync(DocumentOwner ownerType, Guid ownerId, CancellationToken cancellationToken) => ownerType switch
    {
        DocumentOwner.Party => await parties.FindAsync(ownerId, cancellationToken) is not null,
        DocumentOwner.User => await memberships.FindAsync(ownerId, cancellationToken) is not null,
        DocumentOwner.Property => await properties.FindAsync(ownerId, cancellationToken) is not null,
        DocumentOwner.Unit => await units.FindAsync(ownerId, cancellationToken) is not null,
        DocumentOwner.Lease => await leases.FindAsync(ownerId, cancellationToken) is not null,
        DocumentOwner.Payment => await payments.FindAsync(ownerId, cancellationToken) is not null,
        _ => false,
    };

    /// <summary>Some browsers send a whole path. Only the last part is kept, without characters that cannot be shown.</summary>
    private static string CleanName(string fileName) =>
        string.Concat(fileName[(fileName.LastIndexOfAny(['/', '\\']) + 1)..].Where(character => !char.IsControl(character)));
}
