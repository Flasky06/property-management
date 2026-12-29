using PropertyManagement.Entities;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>Loads the invoices, payments and write-offs that a <see cref="LeaseAccount"/> is worked out from.</summary>
public sealed class LeaseAccountReader(IInvoiceRepository invoices, IPaymentRepository payments, IWriteOffRepository writeOffs)
{
    public async Task<LeaseAccount> ReadAsync(Guid leaseId, CancellationToken cancellationToken) =>
        (await ReadAsync([leaseId], cancellationToken))[leaseId];

    /// <summary>The accounts behind a list, loaded in one go.</summary>
    public async Task<Dictionary<Guid, LeaseAccount>> ReadAsync(IEnumerable<Guid> leaseIds, CancellationToken cancellationToken)
    {
        var ids = leaseIds.ToHashSet();
        var made = (await invoices.ListForLeasesAsync(ids, cancellationToken)).ToLookup(invoice => invoice.LeaseId);
        var paid = (await payments.ListForLeasesAsync(ids, cancellationToken)).ToLookup(payment => payment.LeaseId);
        var waived = (await writeOffs.ListForLeasesAsync(ids, cancellationToken)).ToLookup(writeOff => writeOff.LeaseId);
        return ids.ToDictionary(leaseId => leaseId, leaseId => new LeaseAccount(made[leaseId], paid[leaseId], waived[leaseId]));
    }

    /// <summary>The account of every lease that was ever invoiced, by lease.</summary>
    /// <param name="propertyId">Null for every property.</param>
    public async Task<Dictionary<Guid, LeaseAccount>> ReadInvoicedAsync(Guid? propertyId, CancellationToken cancellationToken)
    {
        var paid = (await payments.ListAsync(propertyId, cancellationToken)).ToLookup(payment => payment.LeaseId);
        var waived = (await writeOffs.ListAsync(propertyId, cancellationToken)).ToLookup(writeOff => writeOff.LeaseId);
        return (await invoices.ListAsync(propertyId, cancellationToken))
            .GroupBy(invoice => invoice.LeaseId)
            .ToDictionary(made => made.Key, made => new LeaseAccount(made, paid[made.Key], waived[made.Key]));
    }
}
