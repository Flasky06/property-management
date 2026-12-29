using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryPlatformInvoiceRepository(InMemoryTable<PlatformInvoice> table) : IPlatformInvoiceRepository
{
    private static readonly Lock NumberLock = new();

    public Task<PlatformInvoice?> FindAsync(Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult(table.Find(invoiceId));

    public Task<Page<PlatformInvoice>> SearchAsync(PlatformInvoiceSearch search, PageRequest page, CancellationToken cancellationToken)
    {
        var found = table.Where(invoice =>
            (search.OrganizationId is null || invoice.OrganizationId == search.OrganizationId)
            && (search.Status is null || invoice.Status == search.Status));
        return Task.FromResult(found.OrderByDescending(invoice => invoice.CreatedAt).TakePage(page, found.Count));
    }

    public Task SaveAsync(PlatformInvoice invoice, CancellationToken cancellationToken) => table.SaveAsync(invoice.Id, invoice);

    public Task SaveWithNextNumberAsync(PlatformInvoice invoice, CancellationToken cancellationToken)
    {
        lock (NumberLock)
        {
            invoice.Number = (table.Where(_ => true).Max(existing => existing.Number) ?? 0) + 1;
            return table.SaveAsync(invoice.Id, invoice);
        }
    }
}
