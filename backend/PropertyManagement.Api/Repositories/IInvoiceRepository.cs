using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

public interface IInvoiceRepository
{
    Task<Invoice?> FindAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>Leaves out voided ones.</summary>
    Task<IReadOnlyList<Invoice>> ListForLeaseAsync(Guid leaseId, CancellationToken cancellationToken);

    /// <summary>The invoices of many leases in one go. Leaves out voided ones.</summary>
    Task<IReadOnlyList<Invoice>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken);

    /// <summary>Leaves out voided ones.</summary>
    /// <param name="propertyId">Null for every property.</param>
    Task<IReadOnlyList<Invoice>> ListAsync(Guid? propertyId, CancellationToken cancellationToken);

    /// <summary>Newest month first, then the newest number.</summary>
    Task<Page<Invoice>> SearchAsync(InvoiceSearch search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a new invoice with the next number, unless the lease already has one for that month. The check and the save
    /// are one step, so running invoices twice at once cannot charge anyone twice.
    /// </summary>
    /// <returns>The invoice in the way, or null if this one was saved.</returns>
    Task<Invoice?> AddUnlessMadeAsync(Invoice invoice, CancellationToken cancellationToken);

    Task SaveAsync(Invoice invoice, CancellationToken cancellationToken);
}
