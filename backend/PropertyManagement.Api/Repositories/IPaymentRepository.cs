using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

public interface IPaymentRepository
{
    Task<Payment?> FindAsync(Guid paymentId, CancellationToken cancellationToken);

    /// <summary>Leaves out voided ones.</summary>
    Task<IReadOnlyList<Payment>> ListForLeaseAsync(Guid leaseId, CancellationToken cancellationToken);

    /// <summary>The payments of many leases in one go. Leaves out voided ones.</summary>
    Task<IReadOnlyList<Payment>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken);

    /// <summary>Leaves out voided ones.</summary>
    /// <param name="propertyId">Null for every property.</param>
    Task<IReadOnlyList<Payment>> ListAsync(Guid? propertyId, CancellationToken cancellationToken);

    /// <summary>Latest payment day first, then the newest number.</summary>
    Task<Page<Payment>> SearchAsync(PaymentSearch search, PageRequest page, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a new payment with the next number, unless another one with the same method has the same transaction code.
    /// The check and the save are one step.
    /// </summary>
    /// <param name="allowSimilar">
    /// False also refuses a payment without a code that matches another in lease, method, amount and day.
    /// </param>
    /// <returns>The payment in the way, or null if this one was saved.</returns>
    Task<Payment?> AddUnlessRecordedAsync(Payment payment, bool allowSimilar, CancellationToken cancellationToken);

    Task SaveAsync(Payment payment, CancellationToken cancellationToken);
}
