using System.Text;
using PropertyManagement.Entities;
using PropertyManagement.Models;
using PropertyManagement.Repositories;

namespace PropertyManagement.Services;

/// <summary>For the Super Admin. Charges clients for using the platform.</summary>
public interface IPlatformInvoiceService
{
    Task<Page<PlatformInvoiceResponse>> SearchAsync(PlatformInvoiceSearch search, PageRequest page, CancellationToken cancellationToken);

    Task<Result<PlatformInvoiceResponse>> GetAsync(Guid invoiceId, CancellationToken cancellationToken);

    /// <summary>Prepares a draft to check. The client is not told yet.</summary>
    Task<Result<PlatformInvoiceResponse>> CreateAsync(PlatformInvoiceRequest request, CancellationToken cancellationToken);

    /// <summary>Numbers and dates the invoice and emails it to the client's administrators. It cannot be changed afterwards.</summary>
    Task<Result<PlatformInvoiceResponse>> SendAsync(Guid invoiceId, CancellationToken cancellationToken);

    Task<Result<PlatformInvoiceResponse>> MarkPaidAsync(Guid invoiceId, DateOnly paidOn, CancellationToken cancellationToken);

    /// <summary>A sent invoice keeps its number, and the client is told that it no longer has to be paid.</summary>
    Task<Result<PlatformInvoiceResponse>> VoidAsync(Guid invoiceId, string? reason, CancellationToken cancellationToken);
}

public sealed class PlatformInvoiceService(
    IPlatformInvoiceRepository invoices,
    IOrganizationRepository organizations,
    IUserRepository users,
    IMessageSender messages,
    IServiceScopeFactory scopes,
    Voiding voiding,
    TimeProvider clock) : IPlatformInvoiceService
{
    private const int MaxLines = 50;
    private const int MaxPaymentDays = 365;
    private const decimal MaxQuantity = 1_000_000;
    private const decimal MaxUnitPrice = 100_000_000;

    private static readonly Error NotFound = Error.NotFound("platform_invoice.not_found", "This invoice was not found.");

    public async Task<Page<PlatformInvoiceResponse>> SearchAsync(
        PlatformInvoiceSearch search, PageRequest page, CancellationToken cancellationToken) =>
        (await invoices.SearchAsync(search, page, cancellationToken)).Map(PlatformInvoiceResponse.From);

    public async Task<Result<PlatformInvoiceResponse>> GetAsync(Guid invoiceId, CancellationToken cancellationToken) =>
        await invoices.FindAsync(invoiceId, cancellationToken) is { } invoice ? PlatformInvoiceResponse.From(invoice) : NotFound;

    public async Task<Result<PlatformInvoiceResponse>> CreateAsync(PlatformInvoiceRequest request, CancellationToken cancellationToken)
    {
        var client = await organizations.FindAsync(request.OrganizationId, cancellationToken);

        var check = new Validation();
        check.Check(client is not null, nameof(request.OrganizationId), "Choose one of your clients.");
        var currencyCode = Currencies.Read(check, nameof(request.CurrencyCode), request.CurrencyCode, whenEmpty: Currencies.Default);
        check.Check(request.PaymentDays is >= 0 and <= MaxPaymentDays, nameof(request.PaymentDays), $"Use 0 to {MaxPaymentDays} days.");
        var note = check.Optional(nameof(request.Note), request.Note, 1000);
        check.Check(request.Lines.Count is >= 1 and <= MaxLines, nameof(request.Lines), $"Add 1 to {MaxLines} lines.");
        var lines = request.Lines.Take(MaxLines).Select((line, index) => ReadLine(check, $"{nameof(request.Lines)}[{index}].", line)).ToList();
        if (check.Failed)
        {
            return check.ToError();
        }

        var invoice = new PlatformInvoice
        {
            OrganizationId = client!.Id,
            ClientName = client.Name,
            Status = PlatformInvoiceStatus.Draft,
            CurrencyCode = currencyCode,
            PaymentDays = request.PaymentDays,
            Note = note,
            Lines = lines,
            CreatedAt = clock.GetUtcNow(),
        };
        await invoices.SaveAsync(invoice, cancellationToken);
        return PlatformInvoiceResponse.From(invoice);
    }

    public async Task<Result<PlatformInvoiceResponse>> SendAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        if (await invoices.FindAsync(invoiceId, cancellationToken) is not { } invoice)
        {
            return NotFound;
        }

        if (invoice.Status != PlatformInvoiceStatus.Draft)
        {
            return Error.Conflict("platform_invoice.already_sent", "Only a draft can be sent.");
        }

        var (client, today, recipients) = await ReadClientAsync(invoice.OrganizationId, cancellationToken);
        if (recipients.Count == 0)
        {
            return Error.Conflict("platform_invoice.nobody_to_send_to", "This client has no active administrator to send the invoice to.");
        }

        invoice.ClientName = client.Name;
        invoice.Status = PlatformInvoiceStatus.Sent;
        invoice.IssuedOn = today;
        invoice.DueOn = today.AddDays(invoice.PaymentDays);
        await invoices.SaveWithNextNumberAsync(invoice, cancellationToken);
        await EmailAsync(recipients, $"Invoice {PlatformInvoiceResponse.FormatNumber(invoice.Number)}", Write(invoice), cancellationToken);
        return PlatformInvoiceResponse.From(invoice);
    }

    public async Task<Result<PlatformInvoiceResponse>> MarkPaidAsync(Guid invoiceId, DateOnly paidOn, CancellationToken cancellationToken)
    {
        if (await invoices.FindAsync(invoiceId, cancellationToken) is not { } invoice)
        {
            return NotFound;
        }

        if (invoice.Status != PlatformInvoiceStatus.Sent)
        {
            return Error.Conflict("platform_invoice.not_waiting_for_payment", "Only an invoice that was sent and not yet paid can be marked as paid.");
        }

        var (_, today, _) = await ReadClientAsync(invoice.OrganizationId, cancellationToken);
        var check = new Validation();
        check.Check(paidOn <= today, nameof(PlatformInvoicePaidRequest.PaidOn), "The payment date cannot be in the future.");
        if (check.Failed)
        {
            return check.ToError();
        }

        invoice.Status = PlatformInvoiceStatus.Paid;
        invoice.PaidOn = paidOn;
        await invoices.SaveAsync(invoice, cancellationToken);
        return PlatformInvoiceResponse.From(invoice);
    }

    public async Task<Result<PlatformInvoiceResponse>> VoidAsync(Guid invoiceId, string? reason, CancellationToken cancellationToken)
    {
        if (await invoices.FindAsync(invoiceId, cancellationToken) is not { } invoice)
        {
            return NotFound;
        }

        if (invoice.Status is PlatformInvoiceStatus.Paid or PlatformInvoiceStatus.Void)
        {
            return Error.Conflict("platform_invoice.closed", "This invoice is already paid or void.");
        }

        if (voiding.Apply(invoice, reason) is { } problem)
        {
            return problem;
        }

        var wasSent = invoice.Status == PlatformInvoiceStatus.Sent;
        invoice.Status = PlatformInvoiceStatus.Void;
        await invoices.SaveAsync(invoice, cancellationToken);
        if (wasSent)
        {
            var (_, _, recipients) = await ReadClientAsync(invoice.OrganizationId, cancellationToken);
            var number = PlatformInvoiceResponse.FormatNumber(invoice.Number);
            await EmailAsync(
                recipients, $"Invoice {number} is void", $"Invoice {number} is void. You do not have to pay it.", cancellationToken);
        }

        return PlatformInvoiceResponse.From(invoice);
    }

    private static PlatformInvoiceLine ReadLine(Validation check, string prefix, PlatformInvoiceLineRequest line)
    {
        check.Check(line.Quantity is > 0 and <= MaxQuantity, prefix + nameof(line.Quantity), "Enter a quantity above zero.");
        check.Check(line.UnitPrice is > 0 and <= MaxUnitPrice, prefix + nameof(line.UnitPrice), "Enter a price above zero.");
        check.Check(
            line.UnitPrice is null || decimal.Round(line.UnitPrice.Value, 2) == line.UnitPrice,
            prefix + nameof(line.UnitPrice), "Use at most two decimals.");
        return new PlatformInvoiceLine(
            check.Required(prefix + nameof(line.Description), line.Description, 200), line.Quantity, line.UnitPrice.GetValueOrDefault());
    }

    /// <summary>Works in a scope of the client's own, because the Super Admin is not working inside any organization.</summary>
    private async Task<(Organization Client, DateOnly Today, IReadOnlyList<string> AdministratorEmails)> ReadClientAsync(
        int organizationId, CancellationToken cancellationToken)
    {
        var client = (await organizations.FindAsync(organizationId, cancellationToken))!;
        await using var scope = scopes.CreateAsyncScope();
        var current = scope.ServiceProvider.GetRequiredService<CurrentOrganization>();
        current.Use(client);

        var administratorRoles = (await scope.ServiceProvider.GetRequiredService<IRoleRepository>().ListAsync(cancellationToken))
            .Where(role => role.IsAdministrator)
            .Select(role => role.Id)
            .ToHashSet();
        List<string> emails = [];
        foreach (var membership in await scope.ServiceProvider.GetRequiredService<IMembershipRepository>().ListAsync(cancellationToken))
        {
            if (membership.IsActive && membership.RoleIds.Exists(administratorRoles.Contains))
            {
                emails.Add((await users.FindAsync(membership.UserId, cancellationToken))!.Email);
            }
        }

        return (client, current.Today, emails);
    }

    private async Task EmailAsync(IReadOnlyList<string> recipients, string subject, string text, CancellationToken cancellationToken)
    {
        foreach (var recipient in recipients)
        {
            await messages.SendAsync(new OutgoingMessage(MessageChannel.Email, recipient, subject, text, clock.GetUtcNow()), cancellationToken);
        }
    }

    private static string Write(PlatformInvoice invoice)
    {
        var text = new StringBuilder()
            .AppendLine($"Invoice {PlatformInvoiceResponse.FormatNumber(invoice.Number)} for {invoice.ClientName}")
            .AppendLine($"Issued: {invoice.IssuedOn:d MMMM yyyy}")
            .AppendLine($"Pay by: {invoice.DueOn:d MMMM yyyy}")
            .AppendLine();
        foreach (var line in invoice.Lines)
        {
            text.AppendLine($"{line.Description}: {line.Quantity:0.##} x {line.UnitPrice:N2} = {line.Amount:N2}");
        }

        text.AppendLine().AppendLine($"Total: {invoice.CurrencyCode} {invoice.Total:N2}");
        if (invoice.Note is not null)
        {
            text.AppendLine().AppendLine(invoice.Note);
        }

        return text.ToString();
    }
}
