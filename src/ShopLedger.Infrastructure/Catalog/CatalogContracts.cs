using FluentValidation;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure.Catalog;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(Total / (double)PageSize);
}

public sealed record ProductDto(
    Guid Id, string Sku, string NameAr, string NameEn, string Unit,
    decimal CostPrice, decimal SalePrice, int StockQty, int ReorderLevel, bool IsActive)
{
    public bool LowStock => StockQty <= ReorderLevel;
}

public sealed record ProductQuery(string? Search, int Page = 1, int PageSize = 20, string? Sort = null, bool LowStockOnly = false);

public sealed record CreateProductRequest(
    string Sku, string NameAr, string NameEn, string Unit,
    decimal CostPrice, decimal SalePrice, int StockQty, int ReorderLevel);

public sealed record UpdateProductRequest(
    string NameAr, string NameEn, string Unit,
    decimal CostPrice, decimal SalePrice, int ReorderLevel, bool IsActive);

public sealed record StockAdjustmentRequest(int Delta, StockReason Reason, string? Note);

public sealed record CustomerDto(Guid Id, string Name, string Phone, bool IsActive);

public sealed record CustomerQuery(string? Search, int Page = 1, int PageSize = 20);

public sealed record CreateCustomerRequest(string Name, string Phone);

public sealed record UpdateCustomerRequest(string Name, string Phone, bool IsActive);

public sealed class CreateProductRequestValidator : AbstractValidator<CreateProductRequest>
{
    public CreateProductRequestValidator()
    {
        RuleFor(x => x.Sku).NotEmpty().MaximumLength(32).Matches("^[A-Za-z0-9-]+$")
            .WithMessage("SKU may contain letters, digits and dashes only.");
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.Unit).NotEmpty().MaximumLength(24);
        RuleFor(x => x.CostPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.SalePrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.StockQty).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ReorderLevel).GreaterThanOrEqualTo(0);
    }
}

public sealed class UpdateProductRequestValidator : AbstractValidator<UpdateProductRequest>
{
    public UpdateProductRequestValidator()
    {
        RuleFor(x => x.NameAr).NotEmpty().MaximumLength(200);
        RuleFor(x => x.NameEn).MaximumLength(200);
        RuleFor(x => x.Unit).NotEmpty().MaximumLength(24);
        RuleFor(x => x.CostPrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.SalePrice).GreaterThanOrEqualTo(0);
        RuleFor(x => x.ReorderLevel).GreaterThanOrEqualTo(0);
    }
}

public sealed class StockAdjustmentRequestValidator : AbstractValidator<StockAdjustmentRequest>
{
    public StockAdjustmentRequestValidator()
    {
        RuleFor(x => x.Delta).NotEqual(0).WithMessage("A stock adjustment cannot be zero.");
        RuleFor(x => x.Note).MaximumLength(240);
    }
}

public sealed class CreateCustomerRequestValidator : AbstractValidator<CreateCustomerRequest>
{
    public CreateCustomerRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(160);
        RuleFor(x => x.Phone).MaximumLength(32);
    }
}

public sealed class UpdateCustomerRequestValidator : AbstractValidator<UpdateCustomerRequest>
{
    public UpdateCustomerRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(160);
        RuleFor(x => x.Phone).MaximumLength(32);
    }
}
