using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;
using static PropertyManagement.Services.InvariantText;

namespace PropertyManagement.Services;

/// <summary>Records what a landlord decided not to collect: some or all of what a lease owes, whether or not the tenant has left.</summary>
public interface IWriteOffService
{
    Task<Result<WriteOffResponse>> CreateAsync(Guid leaseId, WriteOffRequest request, CancellationToken cancellationToken);

    /// <summary>For a mistake, or when the tenant pays after all. The amount is owed again.</summary>
    Task<Result<WriteOffResponse>> VoidAsync(Guid writeOffId, string? reason, CancellationToken cancellationToken);

    Task<Result<WriteOffResponse>> GetAsync(Guid writeOffId, CancellationToken cancellationToken);

    Task<Page<WriteOffResponse>> SearchAsync(WriteOffSearch search, PageRequest page, CancellationToken cancellationToken);
}

public sealed class WriteOffService(
    IWriteOffRepository writeOffs,
    ILeaseRepository leases,
    LeaseAccountReader accounts,
    ICurrentOrganization organization,
    Voiding voiding,
    TimeProvider clock) : IWriteOffService
{
    private static readonly Error NotFound = Error.NotFound("write_off.not_found", "This write-off was not found.");

    public async Task<Result<WriteOffResponse>> CreateAsync(Guid leaseId, WriteOffRequest request, CancellationToken cancellationToken)
    {
        var found = await leases.FindSignedAsync(leaseId, cancellationToken);
        if (!found.IsSuccess)
        {
            return found.Error;
        }

        var (lease, today) = (found.Value, organization.Today);
        var account = await accounts.ReadAsync(leaseId, cancellationToken);
        var check = new Validation();
        var amount = check.Amount(nameof(request.Amount), request.Amount);
        var reason = check.Required(nameof(request.Reason), request.Reason, 300);
        check.Check(
            request.InvoiceId is not { } invoiceId || account.FindCharges(invoiceId).Any(),
            nameof(request.InvoiceId), $"This is not an invoice of {lease.Reference}, or it is void.");
        if (check.Failed)
        {
            return check.ToError();
        }

        var unpaid = account.Charges
            .Where(charge => charge.Left > 0 && (request.InvoiceId is null || charge.Invoice.Id == request.InvoiceId))
            .GroupBy(charge => charge.Invoice, (invoice, charges) => (Invoice: invoice, Left: charges.Sum(charge => charge.Left)))
            .ToList();
        var owed = unpaid.Sum(invoice => invoice.Left);
        if (owed == 0)
        {
            return Error.Conflict("write_off.nothing_owed", "There is nothing left to pay, so there is nothing to write off.");
        }

        if (amount > owed)
        {
            check.Add(nameof(request.Amount), Text($"This is more than what is owed, {owed:#,##0.##} {lease.CurrencyCode}."));
            return check.ToError();
        }

        var writeOff = new WriteOff
        {
            OrganizationId = organization.Id,
            LeaseId = leaseId,
            LeaseReference = lease.Reference!,
            PropertyId = lease.PropertyId,
            Rooms = lease.Units.ConvertAll(unit => unit.Name),
            Tenants = lease.GetTermsOn(today).Tenants,
            CurrencyCode = lease.CurrencyCode,
            WrittenOffOn = today,
            Reason = reason,
            CreatedAt = clock.GetUtcNow(),
        };
        foreach (var (invoice, left) in unpaid)
        {
            var part = Math.Min(amount - writeOff.Amount, left);
            if (part > 0)
            {
                writeOff.Invoices.Add(new InvoiceWriteOff(invoice.Id, invoice.Reference, invoice.Month, part));
            }
        }

        return await writeOffs.AddUnlessRecordedAsync(writeOff, request.AllowSimilar, cancellationToken) is { } recorded
            ? Error.Conflict(
                "write_off.similar_exists",
                Text($"{recorded.Reference} already wrote off {recorded.Amount:#,##0.##} {recorded.CurrencyCode} for {recorded.LeaseReference} today. If this is another one, confirm it with allowSimilar."))
            : WriteOffResponse.From(writeOff);
    }

    public async Task<Result<WriteOffResponse>> VoidAsync(Guid writeOffId, string? reason, CancellationToken cancellationToken)
    {
        if (await writeOffs.FindAsync(writeOffId, cancellationToken) is not { } writeOff)
        {
            return NotFound;
        }

        if (writeOff.Voided is not null)
        {
            return Error.Conflict("write_off.already_voided", "This write-off is void.");
        }

        if (voiding.Apply(writeOff, reason) is { } problem)
        {
            return problem;
        }

        await writeOffs.SaveAsync(writeOff, cancellationToken);
        return WriteOffResponse.From(writeOff);
    }

    public async Task<Result<WriteOffResponse>> GetAsync(Guid writeOffId, CancellationToken cancellationToken) =>
        await writeOffs.FindAsync(writeOffId, cancellationToken) is { } writeOff ? WriteOffResponse.From(writeOff) : NotFound;

    public async Task<Page<WriteOffResponse>> SearchAsync(WriteOffSearch search, PageRequest page, CancellationToken cancellationToken) =>
        (await writeOffs.SearchAsync(search, page, cancellationToken)).Map(WriteOffResponse.From);
}
