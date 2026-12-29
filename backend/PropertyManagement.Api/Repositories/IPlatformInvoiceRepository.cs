using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

/// <summary>Not limited to the current organization, because these belong to the platform.</summary>
public interface IPlatformInvoiceRepository
{
    Task<PlatformInvoice?> FindAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>Newest first.</summary>
    Task<Page<PlatformInvoice>> SearchAsync(PlatformInvoiceSearch search, PageRequest page, CancellationToken cancellationToken);

    Task SaveAsync(PlatformInvoice invoice, CancellationToken cancellationToken);

    /// <summary>Gives the invoice the next number and saves it, with no gaps and no number used twice.</summary>
    Task SaveWithNextNumberAsync(PlatformInvoice invoice, CancellationToken cancellationToken);
}
