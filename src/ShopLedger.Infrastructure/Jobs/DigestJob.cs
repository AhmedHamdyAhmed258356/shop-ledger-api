using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure.Jobs;

/// <summary>
/// Builds one shop's digest for one day: what is at or below its reorder level, and what is still
/// unpaid from invoices issued more than a week before that day. Idempotent by the unique index on
/// (ShopId, Date): running it twice for the same day writes nothing the second time.
/// </summary>
public sealed class DigestJob
{
    private readonly AppDbContext _db;

    public DigestJob(AppDbContext db) => _db = db;

    public async Task<bool> RunAsync(DigestJobMessage message, CancellationToken ct = default)
    {
        var existing = await _db.DailyDigests
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.ShopId == message.ShopId && d.Date == message.Date, ct);

        if (existing is not null) return false;

        // The worker has no signed-in user, so the tenancy filter is bypassed and the shop is
        // named explicitly on every query.
        var lowStock = await _db.Products
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.ShopId == message.ShopId && p.IsActive && p.StockQty <= p.ReorderLevel)
            .OrderBy(p => p.StockQty)
            .Select(p => new { p.Id, p.Sku, p.NameAr, p.StockQty, p.ReorderLevel, p.Unit })
            .ToListAsync(ct);

        var cutoff = new DateTimeOffset(message.Date.ToDateTime(TimeOnly.MinValue).AddDays(-7), TimeSpan.Zero);
        var unpaid = await _db.Invoices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(i => i.ShopId == message.ShopId)
            .Where(i => i.Status == InvoiceStatus.Issued || i.Status == InvoiceStatus.PartiallyPaid)
            .Where(i => i.IssuedAt != null && i.IssuedAt < cutoff && i.PaidAmount < i.Total)
            .OrderBy(i => i.Number)
            .Select(i => new { i.Id, i.Number, i.Total, i.PaidAmount, i.IssuedAt })
            .ToListAsync(ct);

        _db.DailyDigests.Add(new DailyDigest
        {
            ShopId = message.ShopId,
            Date = message.Date,
            LowStockCount = lowStock.Count,
            UnpaidInvoiceCount = unpaid.Count,
            UnpaidTotal = unpaid.Sum(i => i.Total - i.PaidAmount),
            Payload = JsonSerializer.Serialize(new { lowStock, unpaid }),
        });

        await _db.SaveChangesAsync(ct);
        return true;
    }
}
