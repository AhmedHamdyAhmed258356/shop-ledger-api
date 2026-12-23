using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure.Catalog;

public sealed class CatalogService
{
    private static readonly CreateProductRequestValidator CreateProductValidator = new();
    private static readonly UpdateProductRequestValidator UpdateProductValidator = new();
    private static readonly StockAdjustmentRequestValidator StockValidator = new();
    private static readonly CreateCustomerRequestValidator CreateCustomerValidator = new();
    private static readonly UpdateCustomerRequestValidator UpdateCustomerValidator = new();

    private readonly AppDbContext _db;
    private readonly MembershipService _membership;

    public CatalogService(AppDbContext db, MembershipService membership)
    {
        _db = db;
        _membership = membership;
    }

    public async Task<PagedResult<ProductDto>> ListProductsAsync(ProductQuery query, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 100);

        var products = _db.Products.AsNoTracking().Where(p => p.ShopId == member.ShopId && p.IsActive);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = $"%{query.Search.Trim()}%";
            products = products.Where(p =>
                EF.Functions.ILike(p.NameAr, term) ||
                EF.Functions.ILike(p.NameEn, term) ||
                EF.Functions.ILike(p.Sku, term));
        }

        if (query.LowStockOnly)
        {
            products = products.Where(p => p.StockQty <= p.ReorderLevel);
        }

        products = query.Sort?.ToLowerInvariant() switch
        {
            "price" => products.OrderBy(p => p.SalePrice).ThenBy(p => p.NameAr),
            "stock" => products.OrderBy(p => p.StockQty).ThenBy(p => p.NameAr),
            "newest" => products.OrderByDescending(p => p.CreatedAt),
            _ => products.OrderBy(p => p.NameAr)
        };

        var total = await products.CountAsync(ct);
        var items = await products
            .Skip((page - 1) * size)
            .Take(size)
            .Select(p => new ProductDto(p.Id, p.Sku, p.NameAr, p.NameEn, p.Unit, p.CostPrice, p.SalePrice, p.StockQty, p.ReorderLevel, p.IsActive))
            .ToListAsync(ct);

        return new PagedResult<ProductDto>(items, page, size, total);
    }

    public async Task<ProductDto> GetProductAsync(Guid id, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        var product = await _db.Products.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id && p.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This product does not exist in your shop.");

        return ToDto(product);
    }

    public async Task<ProductDto> CreateProductAsync(CreateProductRequest request, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        member.RequireOwner();
        await CreateProductValidator.ValidateAndThrowAsync(request, ct);

        var sku = request.Sku.Trim().ToUpperInvariant();
        if (await _db.Products.AnyAsync(p => p.ShopId == member.ShopId && p.Sku == sku, ct))
        {
            throw AppException.Conflict($"SKU {sku} already exists in this shop.");
        }

        var product = new Product
        {
            ShopId = member.ShopId,
            Sku = sku,
            NameAr = request.NameAr.Trim(),
            NameEn = request.NameEn?.Trim() ?? string.Empty,
            Unit = request.Unit.Trim(),
            CostPrice = decimal.Round(request.CostPrice, 2),
            SalePrice = decimal.Round(request.SalePrice, 2),
            StockQty = request.StockQty,
            ReorderLevel = request.ReorderLevel
        };
        _db.Products.Add(product);

        if (request.StockQty > 0)
        {
            _db.StockMovements.Add(new StockMovement
            {
                ShopId = member.ShopId,
                ProductId = product.Id,
                Delta = request.StockQty,
                Reason = StockReason.Purchase,
                ReferenceType = "opening",
                Note = "Opening stock",
                CreatedByUserId = member.UserId
            });
        }

        await _db.SaveChangesAsync(ct);
        return ToDto(product);
    }

    public async Task<ProductDto> UpdateProductAsync(Guid id, UpdateProductRequest request, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        member.RequireOwner();
        await UpdateProductValidator.ValidateAndThrowAsync(request, ct);

        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == id && p.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This product does not exist in your shop.");

        product.NameAr = request.NameAr.Trim();
        product.NameEn = request.NameEn?.Trim() ?? string.Empty;
        product.Unit = request.Unit.Trim();
        product.CostPrice = decimal.Round(request.CostPrice, 2);
        product.SalePrice = decimal.Round(request.SalePrice, 2);
        product.ReorderLevel = request.ReorderLevel;
        product.IsActive = request.IsActive;

        await _db.SaveChangesAsync(ct);
        return ToDto(product);
    }

    public async Task DeleteProductAsync(Guid id, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        member.RequireOwner();

        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == id && p.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This product does not exist in your shop.");

        if (product.StockQty > 0)
        {
            throw AppException.Conflict($"This product still has {product.StockQty} in stock. Adjust it to zero first.");
        }

        product.IsActive = false;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<ProductDto> AdjustStockAsync(Guid id, StockAdjustmentRequest request, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        await StockValidator.ValidateAndThrowAsync(request, ct);

        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == id && p.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This product does not exist in your shop.");

        var newQuantity = product.StockQty + request.Delta;
        if (newQuantity < 0)
        {
            throw AppException.Conflict($"Stock cannot go below zero. {product.NameAr} currently has {product.StockQty}.");
        }

        product.StockQty = newQuantity;
        _db.StockMovements.Add(new StockMovement
        {
            ShopId = member.ShopId,
            ProductId = product.Id,
            Delta = request.Delta,
            Reason = request.Reason,
            ReferenceType = "adjustment",
            Note = request.Note,
            CreatedByUserId = member.UserId
        });

        await _db.SaveChangesAsync(ct);
        return ToDto(product);
    }

    public async Task<PagedResult<CustomerDto>> ListCustomersAsync(CustomerQuery query, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 100);

        var customers = _db.Customers.AsNoTracking().Where(c => c.ShopId == member.ShopId && c.IsActive);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = $"%{query.Search.Trim()}%";
            customers = customers.Where(c => EF.Functions.ILike(c.Name, term) || EF.Functions.ILike(c.Phone, term));
        }

        var total = await customers.CountAsync(ct);
        var items = await customers
            .OrderBy(c => c.Name)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(c => new CustomerDto(c.Id, c.Name, c.Phone, c.IsActive))
            .ToListAsync(ct);

        return new PagedResult<CustomerDto>(items, page, size, total);
    }

    public async Task<CustomerDto> CreateCustomerAsync(CreateCustomerRequest request, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        await CreateCustomerValidator.ValidateAndThrowAsync(request, ct);

        var customer = new Customer
        {
            ShopId = member.ShopId,
            Name = request.Name.Trim(),
            Phone = request.Phone?.Trim() ?? string.Empty
        };

        _db.Customers.Add(customer);
        await _db.SaveChangesAsync(ct);
        return new CustomerDto(customer.Id, customer.Name, customer.Phone, customer.IsActive);
    }

    public async Task<CustomerDto> UpdateCustomerAsync(Guid id, UpdateCustomerRequest request, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        await UpdateCustomerValidator.ValidateAndThrowAsync(request, ct);

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == id && c.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This customer does not exist in your shop.");

        customer.Name = request.Name.Trim();
        customer.Phone = request.Phone?.Trim() ?? string.Empty;
        customer.IsActive = request.IsActive;

        await _db.SaveChangesAsync(ct);
        return new CustomerDto(customer.Id, customer.Name, customer.Phone, customer.IsActive);
    }

    public async Task DeleteCustomerAsync(Guid id, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        member.RequireOwner();

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == id && c.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This customer does not exist in your shop.");

        if (await _db.Invoices.AnyAsync(i => i.CustomerId == id && i.Status != InvoiceStatus.Voided, ct))
        {
            throw AppException.Conflict("This customer has invoices. Void them or keep the customer.");
        }

        customer.IsActive = false;
        await _db.SaveChangesAsync(ct);
    }

    private static ProductDto ToDto(Product p)
        => new(p.Id, p.Sku, p.NameAr, p.NameEn, p.Unit, p.CostPrice, p.SalePrice, p.StockQty, p.ReorderLevel, p.IsActive);
}
