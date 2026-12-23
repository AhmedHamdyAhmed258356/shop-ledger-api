using FluentValidation;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure.Invoices;

public sealed record InvoiceLineRequest(Guid ProductId, int Quantity, decimal? UnitPrice);

public sealed record CreateInvoiceRequest(
    Guid? CustomerId,
    IReadOnlyList<InvoiceLineRequest> Lines,
    decimal Discount = 0m,
    bool IssueImmediately = true);

public sealed record PaymentRequest(decimal Amount, PaymentMethod Method);

public sealed record InvoiceLineDto(Guid ProductId, string Description, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record InvoiceDto(
    Guid Id, long Number, string Status, Guid? CustomerId, string? CustomerName,
    decimal Subtotal, decimal Discount, decimal Total, decimal PaidAmount,
    DateTimeOffset CreatedAt, DateTimeOffset? IssuedAt, IReadOnlyList<InvoiceLineDto> Lines);

public sealed class CreateInvoiceRequestValidator : AbstractValidator<CreateInvoiceRequest>
{
    public CreateInvoiceRequestValidator()
    {
        RuleFor(x => x.Lines).NotEmpty().WithMessage("An invoice needs at least one line.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.Quantity).GreaterThan(0).WithMessage("Quantity must be greater than zero.");
            line.RuleFor(l => l.UnitPrice).GreaterThanOrEqualTo(0).When(l => l.UnitPrice.HasValue);
        });
        RuleFor(x => x.Discount).GreaterThanOrEqualTo(0);
        RuleFor(x => x.Lines)
            .Must(lines => lines.Select(l => l.ProductId).Distinct().Count() == lines.Count)
            .WithMessage("The same product appears on two lines. Combine them.");
    }
}

public sealed class PaymentRequestValidator : AbstractValidator<PaymentRequest>
{
    public PaymentRequestValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.Method).IsInEnum();
    }
}
