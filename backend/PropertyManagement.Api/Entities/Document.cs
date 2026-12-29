namespace PropertyManagement.Entities;

/// <summary>An uploaded file and the record it belongs to. The file itself is kept in the file store.</summary>
public sealed class Document : OrganizationEntity, IVoidable
{
    public required DocumentOwner OwnerType { get; init; }

    public required Guid OwnerId { get; init; }

    public required string FileName { get; init; }

    /// <summary>Worked out from the file's contents, not taken from the uploader.</summary>
    public required string ContentType { get; init; }

    public required long SizeBytes { get; init; }

    public string? Description { get; init; }

    public required Guid UploadedByUserId { get; init; }

    public required DateTimeOffset UploadedAt { get; init; }

    public Voided? Voided { get; set; }
}
