namespace ShopLedger.Domain;

/// <summary>
/// The invoice state machine and the money rules, in one place, so the API layer cannot invent its own.
/// Prices are VAT-inclusive (how Egyptian retail prices are quoted), so there is no tax line in v1.
/// </summary>
public static class InvoiceRules
{
    private static readonly Dictionary<InvoiceStatus, InvoiceStatus[]> Allowed = new()
    {
        [InvoiceStatus.Draft] = new[] { InvoiceStatus.Issued, InvoiceStatus.Voided },
        [InvoiceStatus.Issued] = new[] { InvoiceStatus.PartiallyPaid, InvoiceStatus.Paid, InvoiceStatus.Voided },
        [InvoiceStatus.PartiallyPaid] = new[] { InvoiceStatus.Paid, InvoiceStatus.Voided },
        [InvoiceStatus.Paid] = Array.Empty<InvoiceStatus>(),
        [InvoiceStatus.Voided] = Array.Empty<InvoiceStatus>()
    };

    public static bool CanTransition(InvoiceStatus from, InvoiceStatus to)
        => Allowed.TryGetValue(from, out var targets) && targets.Contains(to);

    public static void EnsureTransition(InvoiceStatus from, InvoiceStatus to)
    {
        if (!CanTransition(from, to))
        {
            throw AppException.Conflict($"An invoice cannot go from {from} to {to}.");
        }
    }

    /// <summary>A paid invoice is terminal. Correcting one needs a credit note, which v1 does not have.</summary>
    public static void EnsureCanVoid(Invoice invoice)
    {
        if (invoice.Status == InvoiceStatus.Voided)
        {
            throw AppException.Conflict("This invoice is already voided.");
        }

        if (invoice.PaidAmount != 0m)
        {
            throw AppException.Conflict(
                $"This invoice has {invoice.PaidAmount:0.00} paid against it. Refund it before voiding.");
        }

        EnsureTransition(invoice.Status, InvoiceStatus.Voided);
    }

    /// <summary>Line total: quantity times unit price, rounded once, away from zero.</summary>
    public static decimal LineTotal(int quantity, decimal unitPrice)
        => decimal.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);

    /// <summary>Subtotal is the sum of the rounded line totals; the discount is rounded once and capped at the subtotal.</summary>
    public static (decimal Subtotal, decimal Discount, decimal Total) Totals(IEnumerable<InvoiceLine> lines, decimal discount)
    {
        var subtotal = lines.Sum(l => l.LineTotal);
        var appliedDiscount = decimal.Round(Math.Clamp(discount, 0m, subtotal), 2, MidpointRounding.AwayFromZero);
        return (subtotal, appliedDiscount, subtotal - appliedDiscount);
    }

    /// <summary>Applies the paid amount and returns the next status. Rejects overpayment.</summary>
    public static (decimal PaidAmount, InvoiceStatus Status) ApplyPayment(Invoice invoice, decimal amount)
    {
        if (amount <= 0m)
        {
            throw AppException.Conflict("A payment must be greater than zero.");
        }

        if (invoice.Status is InvoiceStatus.Draft or InvoiceStatus.Voided)
        {
            throw AppException.Conflict($"A {invoice.Status} invoice cannot take a payment.");
        }

        var paid = decimal.Round(invoice.PaidAmount + amount, 2, MidpointRounding.AwayFromZero);
        if (paid > invoice.Total)
        {
            var remaining = invoice.Total - invoice.PaidAmount;
            throw AppException.Conflict($"That is more than the {remaining:0.00} still owed on this invoice.");
        }

        var status = paid == invoice.Total ? InvoiceStatus.Paid : InvoiceStatus.PartiallyPaid;
        EnsureTransition(invoice.Status, status);
        return (paid, status);
    }
}
