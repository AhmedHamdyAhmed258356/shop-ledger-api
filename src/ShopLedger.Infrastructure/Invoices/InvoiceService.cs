using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ShopLedger.Domain;
using ShopLedger.Infrastructure.Catalog;

namespace ShopLedger.Infrastructure.Invoices;

public sealed class InvoiceService
{
    private static readonly CreateInvoiceRequestValidator CreateValidator = new();
    private static readonly PaymentRequestValidator PaymentValidator = new();

    private readonly AppDbContext _db;
    private readonly MembershipService _membership;

    public InvoiceService(AppDbContext db, MembershipService membership)
    {
        _db = db;
        _membership = membership;
    }

    public async Task<InvoiceDto> CreateAsync(CreateInvoiceRequest request, string? idempotencyKey, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        await CreateValidator.ValidateAndThrowAsync(request, ct);

        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await _db.Invoices
                .Include(i => i.Lines)
                .Include(i => i.Customer)
                .FirstOrDefaultAsync(i => i.ShopId == member.ShopId && i.IdempotencyKey == idempotencyKey, ct);

            if (existing is not null)
            {
                return ToDto(existing);
            }
        }

        var strategy = _db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
        _db.ChangeTracker.Clear();
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var number = await NextInvoiceNumberAsync(member.ShopId, ct);

        var productIds = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products
            .Where(p => p.ShopId == member.ShopId && productIds.Contains(p.Id))
            .ToListAsync(ct);

        if (products.Count != productIds.Count)
        {
            throw AppException.NotFound("One of the products on this invoice does not exist in your shop.");
        }

        var invoice = new Invoice
        {
            ShopId = member.ShopId,
            Number = number,
            CustomerId = request.CustomerId,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
            Status = InvoiceStatus.Draft
        };

        foreach (var line in request.Lines)
        {
            var product = products.Single(p => p.Id == line.ProductId);
            var unitPrice = line.UnitPrice ?? product.SalePrice;

            invoice.Lines.Add(new InvoiceLine
            {
                InvoiceId = invoice.Id,
                ProductId = product.Id,
                Description = product.NameAr,
                Quantity = line.Quantity,
                UnitPrice = decimal.Round(unitPrice, 2, MidpointRounding.AwayFromZero),
                LineTotal = InvoiceRules.LineTotal(line.Quantity, unitPrice)
            });
        }

        var (subtotal, discount, total) = InvoiceRules.Totals(invoice.Lines, request.Discount);
        invoice.Subtotal = subtotal;
        invoice.Discount = discount;
        invoice.Total = total;

        if (request.IssueImmediately)
        {
            IssueStock(invoice, products, member.UserId);
            InvoiceRules.EnsureTransition(InvoiceStatus.Draft, InvoiceStatus.Issued);
            invoice.Status = InvoiceStatus.Issued;
            invoice.IssuedAt = DateTimeOffset.UtcNow;
        }

        _db.Invoices.Add(invoice);

        try
        {
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(ct);
            throw AppException.Conflict(
                "The stock of one of these products changed while the invoice was being written. Reload and try again.");
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);

            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                var existing = await _db.Invoices
                    .Include(i => i.Lines)
                    .Include(i => i.Customer)
                    .FirstOrDefaultAsync(i => i.ShopId == member.ShopId && i.IdempotencyKey == idempotencyKey, ct);

                if (existing is not null)
                {
                    return ToDto(existing);
                }
            }

            throw;
        }

        return await GetAsync(invoice.Id, user, ct);
        });
    }

    public async Task<InvoiceDto> GetAsync(Guid id, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        var invoice = await _db.Invoices
            .AsNoTracking()
            .Include(i => i.Lines)
            .Include(i => i.Customer)
            .FirstOrDefaultAsync(i => i.Id == id && i.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This invoice does not exist in your shop.");

        return ToDto(invoice);
    }

    public async Task<PagedResult<InvoiceDto>> ListAsync(DateTimeOffset? from, DateTimeOffset? to, InvoiceStatus? status, Guid? customerId, int page, int pageSize, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        var currentPage = Math.Max(1, page);
        var size = Math.Clamp(pageSize, 1, 100);

        var invoices = _db.Invoices
            .AsNoTracking()
            .Include(i => i.Lines)
            .Include(i => i.Customer)
            .Where(i => i.ShopId == member.ShopId);

        // Npgsql only writes a DateTimeOffset to timestamptz when it is UTC, so any offset a
        // caller sends (Cairo is +02:00) is normalised here instead of failing inside the query.
        if (from is not null)
        {
            var fromUtc = from.Value.ToUniversalTime();
            invoices = invoices.Where(i => i.CreatedAt >= fromUtc);
        }

        if (to is not null)
        {
            var toUtc = to.Value.ToUniversalTime();
            invoices = invoices.Where(i => i.CreatedAt <= toUtc);
        }
        if (status is not null) invoices = invoices.Where(i => i.Status == status);
        if (customerId is not null) invoices = invoices.Where(i => i.CustomerId == customerId);

        var total = await invoices.CountAsync(ct);
        var items = await invoices
            .OrderByDescending(i => i.Number)
            .Skip((currentPage - 1) * size)
            .Take(size)
            .ToListAsync(ct);

        return new PagedResult<InvoiceDto>(items.Select(ToDto).ToList(), currentPage, size, total);
    }

    public async Task<InvoiceDto> AddPaymentAsync(Guid id, PaymentRequest request, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);
        await PaymentValidator.ValidateAndThrowAsync(request, ct);

        var strategy = _db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
        _db.ChangeTracker.Clear();
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var invoice = await _db.Invoices
            .Include(i => i.Lines)
            .Include(i => i.Customer)
            .FirstOrDefaultAsync(i => i.Id == id && i.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This invoice does not exist in your shop.");

        var (paid, status) = InvoiceRules.ApplyPayment(invoice, request.Amount);
        invoice.PaidAmount = paid;
        invoice.Status = status;

        _db.Payments.Add(new Payment
        {
            ShopId = member.ShopId,
            InvoiceId = invoice.Id,
            Amount = decimal.Round(request.Amount, 2, MidpointRounding.AwayFromZero),
            Method = request.Method,
            CreatedByUserId = member.UserId
        });

        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ToDto(invoice);
        });
    }

    public async Task<InvoiceDto> VoidAsync(Guid id, ICurrentUser user, CancellationToken ct)
    {
        var member = await _membership.RequireAsync(user, ct);

        var strategy = _db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
        _db.ChangeTracker.Clear();
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var invoice = await _db.Invoices
            .Include(i => i.Lines)
            .Include(i => i.Customer)
            .FirstOrDefaultAsync(i => i.Id == id && i.ShopId == member.ShopId, ct)
            ?? throw AppException.NotFound("This invoice does not exist in your shop.");

        InvoiceRules.EnsureCanVoid(invoice);

        if (invoice.Status != InvoiceStatus.Draft)
        {
            var productIds = invoice.Lines.Select(l => l.ProductId).ToList();
            var products = await _db.Products
                .Where(p => p.ShopId == member.ShopId && productIds.Contains(p.Id))
                .ToListAsync(ct);

            foreach (var line in invoice.Lines)
            {
                var product = products.Single(p => p.Id == line.ProductId);
                product.StockQty += line.Quantity;

                _db.StockMovements.Add(new StockMovement
                {
                    ShopId = member.ShopId,
                    ProductId = product.Id,
                    Delta = line.Quantity,
                    Reason = StockReason.Return,
                    ReferenceType = "invoice-void",
                    ReferenceId = invoice.Id,
                    Note = $"Void of invoice {invoice.Number}",
                    CreatedByUserId = member.UserId
                });
            }
        }

        invoice.Status = InvoiceStatus.Voided;

        try
        {
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(ct);
            throw AppException.Conflict("This invoice was already voided by another request.");
        }

        return ToDto(invoice);
        });
    }

    private void IssueStock(Invoice invoice, List<Product> products, Guid userId)
    {
        foreach (var line in invoice.Lines)
        {
            var product = products.Single(p => p.Id == line.ProductId);

            if (product.StockQty < line.Quantity)
            {
                throw AppException.Conflict(
                    $"{product.NameAr} has {product.StockQty} in stock and the invoice asks for {line.Quantity}.");
            }

            product.StockQty -= line.Quantity;

            _db.StockMovements.Add(new StockMovement
            {
                ShopId = invoice.ShopId,
                ProductId = product.Id,
                Delta = -line.Quantity,
                Reason = StockReason.Sale,
                ReferenceType = "invoice",
                ReferenceId = invoice.Id,
                Note = $"Invoice {invoice.Number}",
                CreatedByUserId = userId
            });
        }
    }

    /// <summary>
    /// Allocates the next invoice number atomically. The UPDATE takes the row lock and holds it
    /// until the invoice transaction commits, so numbers cannot be duplicated; a rollback leaves a gap.
    /// </summary>
    private async Task<long> NextInvoiceNumberAsync(Guid shopId, CancellationToken ct)
    {
        var allocated = await TryAllocateAsync(shopId, ct);
        if (allocated is not null)
        {
            return allocated.Value;
        }

        _db.ShopCounters.Add(new ShopCounter { ShopId = shopId, NextInvoiceNumber = 2 });

        try
        {
            await _db.SaveChangesAsync(ct);
            return 1;
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            var second = await TryAllocateAsync(shopId, ct);
            return second ?? throw AppException.Conflict("Could not allocate an invoice number. Try again.");
        }
    }

    private async Task<long?> TryAllocateAsync(Guid shopId, CancellationToken ct)
    {
        var connection = _db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await connection.OpenAsync(ct);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText =
            "UPDATE \"ShopCounters\" SET \"NextInvoiceNumber\" = \"NextInvoiceNumber\" + 1 " +
            "WHERE \"ShopId\" = @shop RETURNING \"NextInvoiceNumber\" - 1";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "shop";
        parameter.Value = shopId;
        command.Parameters.Add(parameter);

        var result = await command.ExecuteScalarAsync(ct);
        return result is null or DBNull ? null : Convert.ToInt64(result);
    }

    private static InvoiceDto ToDto(Invoice invoice) => new(
        invoice.Id,
        invoice.Number,
        invoice.Status.ToString(),
        invoice.CustomerId,
        invoice.Customer?.Name,
        invoice.Subtotal,
        invoice.Discount,
        invoice.Total,
        invoice.PaidAmount,
        invoice.CreatedAt,
        invoice.IssuedAt,
        invoice.Lines
            .OrderBy(l => l.Description)
            .Select(l => new InvoiceLineDto(l.ProductId, l.Description, l.Quantity, l.UnitPrice, l.LineTotal))
            .ToList());
}
