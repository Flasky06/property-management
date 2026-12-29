using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryUtilityBillRepository(InMemoryTable<UtilityBill> table, ICurrentOrganization organization) : IUtilityBillRepository
{
    private readonly OrganizationRows<UtilityBill> _bills = new(table, organization);

    public Task<UtilityBill?> FindAsync(Guid billId, CancellationToken cancellationToken) => Task.FromResult(_bills.Find(billId));

    public Task<IReadOnlyList<UtilityBill>> ListAsync(Guid unitId, Guid chargeTypeId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UtilityBill>>(
            [.. _bills
                .Where(bill => bill.Voided is null && bill.UnitId == unitId && bill.ChargeTypeId == chargeTypeId)
                .OrderBy(bill => bill.Month)
                .ThenBy(bill => bill.CreatedAt)]);

    public Task<IReadOnlyList<UtilityBill>> ListForLeaseAsync(Guid leaseId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UtilityBill>>(_bills.Where(bill => bill.Voided is null && bill.LeaseId == leaseId));

    public Task<IReadOnlyList<UtilityBill>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<UtilityBill>>(
            _bills.Where(bill => bill.Voided is null && bill.LeaseId is { } leaseId && leaseIds.Contains(leaseId)));

    public Task<Page<UtilityBill>> SearchAsync(UtilityBillSearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_bills.GetPage(
            page,
            bill =>
                (search.IncludeVoided || bill.Voided is null)
                && (search.PropertyId is null || bill.PropertyId == search.PropertyId)
                && (search.UnitId is null || bill.UnitId == search.UnitId)
                && (search.LeaseId is null || bill.LeaseId == search.LeaseId)
                && (search.ChargeTypeId is null || bill.ChargeTypeId == search.ChargeTypeId)
                && (search.Month is null || bill.Month == Months.StartOf(search.Month.Value)),
            found => found
                .OrderByDescending(bill => bill.Month)
                .ThenBy(bill => bill.UnitNumber, StringComparer.OrdinalIgnoreCase)
                .ThenBy(bill => bill.ChargeName)
                .ThenByDescending(bill => bill.CreatedAt)));

    public Task SaveAsync(UtilityBill bill, CancellationToken cancellationToken) => _bills.SaveAsync(bill);
}
