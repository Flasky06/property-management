using PropertyManagement.Entities;

namespace PropertyManagement.Repositories;

public interface IDocumentRepository
{
    Task<Document?> FindAsync(Guid documentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Document>> ListAsync(DocumentOwner ownerType, Guid ownerId, CancellationToken cancellationToken);

    Task SaveAsync(Document document, CancellationToken cancellationToken);
}

/// <summary>Keeps the files themselves, outside the database. It does not check who is asking, so only DocumentService should use it.</summary>
public interface IFileStore
{
    Task SaveAsync(Document document, Stream content, CancellationToken cancellationToken);

    Task<Stream> OpenAsync(Document document, CancellationToken cancellationToken);
}
