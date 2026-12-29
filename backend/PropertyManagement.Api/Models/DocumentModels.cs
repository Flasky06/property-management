using PropertyManagement.Entities;

namespace PropertyManagement.Models;

public sealed record DocumentUpload(string FileName, Stream Content, string? Description);

public sealed record DocumentResponse(
    Guid Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    string? Description,
    Guid UploadedByUserId,
    DateTimeOffset UploadedAt,
    VoidedResponse? Voided)
{
    public static DocumentResponse From(Document document) => new(
        document.Id,
        document.FileName,
        document.ContentType,
        document.SizeBytes,
        document.Description,
        document.UploadedByUserId,
        document.UploadedAt,
        VoidedResponse.From(document.Voided));
}

public sealed record DocumentFile(string FileName, string ContentType, Stream Content);
