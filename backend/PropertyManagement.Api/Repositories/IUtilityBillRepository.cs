using PropertyManagement.Entities;
using PropertyManagement.Models;

namespace PropertyManagement.Repositories;

public interface IUtilityBillRepository
{
    Task<UtilityBill?> FindAsync(Guid billId, CancellationToken cancellationToken);

    /// <summary>A unit's bills for one charge, oldest first. Leaves out voided ones.</summary>
    Task<IReadOnlyList<UtilityBill>> ListAsync(Guid unitId, Guid chargeTypeId, CancellationToken cancellationToken);

    /// <summary>A tenant's bills. Leaves out voided ones.</summary>
    Task<IReadOnlyList<UtilityBill>> ListForLeaseAsync(Guid leaseId, CancellationToken cancellationToken);

    /// <summary>The bills of many tenants in one go. Leaves out voided ones.</summary>
    Task<IReadOnlyList<UtilityBill>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken);

    /// <summary>Newest month first, then by unit and charge.</summary>
    Task<Page<UtilityBill>> SearchAsync(UtilityBillSearch search, PageRequest page, CancellationToken cancellationToken);

    Task SaveAsync(UtilityBill bill, CancellationToken cancellationToken);
}
