using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Services;

namespace PropertyManagement.Repositories.InMemory;

public sealed class InMemoryInvoiceRepository(InMemoryTable<Invoice> table, ICurrentOrganization organization) : IInvoiceRepository
{
    private readonly OrganizationRows<Invoice> _invoices = new(table, organization);

    public Task<Invoice?> FindAsync(Guid invoiceId, CancellationToken cancellationToken) => Task.FromResult(_invoices.Find(invoiceId));

    public Task<IReadOnlyList<Invoice>> ListForLeaseAsync(Guid leaseId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Invoice>>(_invoices.Where(invoice => invoice.Voided is null && invoice.LeaseId == leaseId));

    public Task<IReadOnlyList<Invoice>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Invoice>>(_invoices.Where(invoice => invoice.Voided is null && leaseIds.Contains(invoice.LeaseId)));

    public Task<IReadOnlyList<Invoice>> ListAsync(Guid? propertyId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Invoice>>(
            _invoices.Where(invoice => invoice.Voided is null && (propertyId is null || invoice.PropertyId == propertyId)));

    public Task<Page<Invoice>> SearchAsync(InvoiceSearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_invoices.GetPage(
            page,
            invoice =>
                (search.IncludeVoided || invoice.Voided is null)
                && (search.PropertyId is null || invoice.PropertyId == search.PropertyId)
                && (search.LeaseId is null || invoice.LeaseId == search.LeaseId)
                && (search.TenantId is null || invoice.Tenants.Exists(tenant => tenant.PartyId == search.TenantId))
                && (search.Month is null || invoice.Month == Months.StartOf(search.Month.Value)),
            found => found.OrderByDescending(invoice => invoice.Month).ThenByDescending(invoice => invoice.Number)));

    public Task<Invoice?> AddUnlessMadeAsync(Invoice invoice, CancellationToken cancellationToken) =>
        _invoices.SaveUnlessAsync(
            invoice, other => other.Voided is null && other.LeaseId == invoice.LeaseId && other.Month == invoice.Month);

    public Task SaveAsync(Invoice invoice, CancellationToken cancellationToken) => _invoices.SaveAsync(invoice);
}

public sealed class InMemoryPaymentRepository(InMemoryTable<Payment> table, ICurrentOrganization organization) : IPaymentRepository
{
    private readonly OrganizationRows<Payment> _payments = new(table, organization);

    public Task<Payment?> FindAsync(Guid paymentId, CancellationToken cancellationToken) => Task.FromResult(_payments.Find(paymentId));

    public Task<IReadOnlyList<Payment>> ListForLeaseAsync(Guid leaseId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Payment>>(_payments.Where(payment => payment.Voided is null && payment.LeaseId == leaseId));

    public Task<IReadOnlyList<Payment>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Payment>>(_payments.Where(payment => payment.Voided is null && leaseIds.Contains(payment.LeaseId)));

    public Task<IReadOnlyList<Payment>> ListAsync(Guid? propertyId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Payment>>(
            _payments.Where(payment => payment.Voided is null && (propertyId is null || payment.PropertyId == propertyId)));

    public Task<Page<Payment>> SearchAsync(PaymentSearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_payments.GetPage(
            page,
            payment =>
                (search.IncludeVoided || payment.Voided is null)
                && (search.PropertyId is null || payment.PropertyId == search.PropertyId)
                && (search.LeaseId is null || payment.LeaseId == search.LeaseId)
                && (search.TenantId is null || payment.Tenants.Exists(tenant => tenant.PartyId == search.TenantId))
                && (search.PaymentMethodId is null || payment.PaymentMethodId == search.PaymentMethodId)
                && (search.TransactionCode is null || TextFilter.Same(payment.TransactionCode, search.TransactionCode.Trim()))
                && (search.From is null || payment.PaidOn >= search.From)
                && (search.To is null || payment.PaidOn <= search.To),
            found => found.OrderByDescending(payment => payment.PaidOn).ThenByDescending(payment => payment.Number)));

    public Task<Payment?> AddUnlessRecordedAsync(Payment payment, bool allowSimilar, CancellationToken cancellationToken) =>
        _payments.SaveUnlessAsync(
            payment,
            other => other.Voided is null && other.PaymentMethodId == payment.PaymentMethodId
                && (payment.TransactionCode is not null
                    ? TextFilter.Same(other.TransactionCode, payment.TransactionCode)
                    : !allowSimilar && other.TransactionCode is null
                        && (other.LeaseId, other.Amount, other.PaidOn) == (payment.LeaseId, payment.Amount, payment.PaidOn)));

    public Task SaveAsync(Payment payment, CancellationToken cancellationToken) => _payments.SaveAsync(payment);
}

public sealed class InMemoryWriteOffRepository(InMemoryTable<WriteOff> table, ICurrentOrganization organization) : IWriteOffRepository
{
    private readonly OrganizationRows<WriteOff> _writeOffs = new(table, organization);

    public Task<WriteOff?> FindAsync(Guid writeOffId, CancellationToken cancellationToken) => Task.FromResult(_writeOffs.Find(writeOffId));

    public Task<IReadOnlyList<WriteOff>> ListForLeasesAsync(IReadOnlySet<Guid> leaseIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WriteOff>>(_writeOffs.Where(writeOff => writeOff.Voided is null && leaseIds.Contains(writeOff.LeaseId)));

    public Task<IReadOnlyList<WriteOff>> ListAsync(Guid? propertyId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WriteOff>>(
            _writeOffs.Where(writeOff => writeOff.Voided is null && (propertyId is null || writeOff.PropertyId == propertyId)));

    public Task<Page<WriteOff>> SearchAsync(WriteOffSearch search, PageRequest page, CancellationToken cancellationToken) =>
        Task.FromResult(_writeOffs.GetPage(
            page,
            writeOff =>
                (search.IncludeVoided || writeOff.Voided is null)
                && (search.PropertyId is null || writeOff.PropertyId == search.PropertyId)
                && (search.LeaseId is null || writeOff.LeaseId == search.LeaseId)
                && (search.TenantId is null || writeOff.Tenants.Exists(tenant => tenant.PartyId == search.TenantId))
                && (search.From is null || writeOff.WrittenOffOn >= search.From)
                && (search.To is null || writeOff.WrittenOffOn <= search.To),
            found => found.OrderByDescending(writeOff => writeOff.WrittenOffOn).ThenByDescending(writeOff => writeOff.Number)));

    public Task<WriteOff?> AddUnlessRecordedAsync(WriteOff writeOff, bool allowSimilar, CancellationToken cancellationToken) =>
        _writeOffs.SaveUnlessAsync(
            writeOff,
            other => !allowSimilar && other.Voided is null
                && (other.LeaseId, other.Amount, other.WrittenOffOn) == (writeOff.LeaseId, writeOff.Amount, writeOff.WrittenOffOn));

    public Task SaveAsync(WriteOff writeOff, CancellationToken cancellationToken) => _writeOffs.SaveAsync(writeOff);
}
