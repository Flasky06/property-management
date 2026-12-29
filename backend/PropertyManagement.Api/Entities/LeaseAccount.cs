namespace PropertyManagement.Entities;

/// <summary>
/// Works out what a tenant owes: each payment settles the oldest charge first, and what is left over waits for the next
/// invoice. A write-off only lowers the invoices it names. Never stored, so it cannot disagree with the records behind it,
/// and voiding one of them corrects everything at once.
/// </summary>
public sealed class LeaseAccount
{
    /// <summary>Void records are left out, so they count as zero.</summary>
    public LeaseAccount(IEnumerable<Invoice> invoices, IEnumerable<Payment> payments, IEnumerable<WriteOff> writeOffs)
    {
        Charges =
        [
            .. invoices
                .Where(invoice => invoice.Voided is null)
                .OrderBy(invoice => invoice.DueOn)
                .ThenBy(invoice => invoice.Month)
                .SelectMany(invoice => invoice.Lines.OrderBy(line => line.From).Select(line => new AccountCharge(invoice, line))),
        ];
        Payments = [.. payments.Where(payment => payment.Voided is null).OrderBy(payment => payment.PaidOn).ThenBy(payment => payment.Number)];

        // From the last line back, because payments start at the first. So each payment stays on the charge it was made for.
        foreach (var writeOff in writeOffs.Where(writeOff => writeOff.Voided is null).OrderBy(writeOff => writeOff.Number))
        {
            foreach (var part in writeOff.Invoices)
            {
                Settle(FindCharges(part.InvoiceId).Reverse(), part.Amount, (charge, used) => charge.WriteOffs.Add(new WriteOffUse(writeOff, used)));
            }
        }

        foreach (var payment in Payments)
        {
            Settle(Charges, payment.Amount, (charge, used) => charge.Uses.Add(new PaymentUse(payment, used)));
        }
    }

    /// <summary>In the order they are settled.</summary>
    public IReadOnlyList<AccountCharge> Charges { get; }

    /// <summary>In the order they are used.</summary>
    public IReadOnlyList<Payment> Payments { get; }

    public decimal Charged => Charges.Sum(charge => charge.Line.Amount);

    public decimal Paid => Payments.Sum(payment => payment.Amount);

    public decimal WrittenOff => Charges.Sum(charge => charge.WrittenOff);

    /// <summary>Everything still to pay, including what is not due yet.</summary>
    public decimal Owed => Charges.Sum(charge => charge.Left);

    /// <summary>Money that no invoice has used yet.</summary>
    public decimal Overpaid => Paid - Charges.Sum(charge => charge.Paid);

    /// <summary>What the tenant owed at the end of a month, for the charges up to then. Below zero if they were ahead.</summary>
    public decimal GetBalance(DateOnly month)
    {
        var lastDay = Months.EndOf(month);
        var charges = Charges.Where(charge => charge.Month <= month).ToList();
        return charges.Sum(charge => charge.Line.Amount)
            - charges.SelectMany(charge => charge.WriteOffs).Where(use => use.WriteOff.WrittenOffOn <= lastDay).Sum(use => use.Amount)
            - Payments.Where(payment => payment.PaidOn <= lastDay).Sum(payment => payment.Amount);
    }

    /// <summary>Still to pay although the due day has passed, oldest first.</summary>
    public IEnumerable<AccountCharge> FindOverdue(DateOnly today) => Charges.Where(charge => charge.Left > 0 && charge.Invoice.DueOn < today);

    public IEnumerable<AccountCharge> FindCharges(Guid invoiceId) => Charges.Where(charge => charge.Invoice.Id == invoiceId);

    /// <summary>What a payment was used for.</summary>
    public IEnumerable<(Invoice Invoice, decimal Amount)> FindUses(Guid paymentId) =>
        from charge in Charges
        from use in charge.Uses
        where use.Payment.Id == paymentId
        select (charge.Invoice, use.Amount);

    public InvoiceStatus GetStatus(Invoice invoice, DateOnly today)
    {
        if (invoice.Voided is not null)
        {
            return InvoiceStatus.Void;
        }

        var charges = FindCharges(invoice.Id).ToList();
        return charges.Exists(charge => charge.Left > 0)
            ? invoice.DueOn < today ? InvoiceStatus.Overdue
                : charges.Exists(charge => charge.Paid > 0) ? InvoiceStatus.PartlyPaid
                : InvoiceStatus.Unpaid
            : charges.Exists(charge => charge.WrittenOff > 0) ? InvoiceStatus.WrittenOff
            : InvoiceStatus.Paid;
    }

    /// <summary>Uses an amount on each charge in turn until nothing is left of it.</summary>
    private static void Settle(IEnumerable<AccountCharge> charges, decimal amount, Action<AccountCharge, decimal> use)
    {
        foreach (var charge in charges.Where(charge => charge.Left > 0))
        {
            var used = Math.Min(amount, charge.Left);
            use(charge, used);
            amount -= used;
            if (amount == 0)
            {
                break;
            }
        }
    }
}

/// <summary>One line of an invoice, with the payments that settled it and what was written off.</summary>
public sealed record AccountCharge(Invoice Invoice, InvoiceLine Line)
{
    public List<PaymentUse> Uses { get; } = [];

    public List<WriteOffUse> WriteOffs { get; } = [];

    public decimal Paid => Uses.Sum(use => use.Amount);

    public decimal WrittenOff => WriteOffs.Sum(use => use.Amount);

    public decimal Left => Line.Amount - Paid - WrittenOff;

    /// <summary>The month it belongs to in histories: the one it covers, not the one it was invoiced in.</summary>
    public DateOnly Month => Months.StartOf(Line.From);
}

public sealed record PaymentUse(Payment Payment, decimal Amount);

public sealed record WriteOffUse(WriteOff WriteOff, decimal Amount);
