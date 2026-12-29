using System.Collections.Concurrent;
using PropertyManagement.Entities;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryDocumentRepository(InMemoryTable<Document> table, ICurrentOrganization organization) : IDocumentRepository
{
    private readonly OrganizationRows<Document> _documents = new(table, organization);

    public Task<Document?> FindAsync(Guid documentId, CancellationToken cancellationToken) => Task.FromResult(_documents.Find(documentId));

    public Task<IReadOnlyList<Document>> ListAsync(DocumentOwner ownerType, Guid ownerId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Document>>(
            [.. _documents.Where(document => document.OwnerType == ownerType && document.OwnerId == ownerId)
                .OrderByDescending(document => document.UploadedAt)]);

    public Task SaveAsync(Document document, CancellationToken cancellationToken) => _documents.SaveAsync(document);
}

public sealed class InMemoryFileStore : IFileStore
{
    private readonly ConcurrentDictionary<Guid, byte[]> _files = new();

    public async Task SaveAsync(Document document, Stream content, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        _files[document.Id] = copy.ToArray();
    }

    public Task<Stream> OpenAsync(Document document, CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new MemoryStream(_files[document.Id], writable: false));
}
