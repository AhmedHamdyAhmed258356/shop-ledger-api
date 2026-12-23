using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure;

public sealed class AppDbContext : DbContext
{
    private readonly ICurrentUser _currentUser;

    public AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUser currentUser) : base(options)
    {
        _currentUser = currentUser;
    }

    public DbSet<Shop> Shops => Set<Shop>();
    public DbSet<User> Users => Set<User>();
    public DbSet<ShopMember> ShopMembers => Set<ShopMember>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ShopCounter> ShopCounters => Set<ShopCounter>();
    public DbSet<DailyDigest> DailyDigests => Set<DailyDigest>();

    private Guid CurrentShopId => _currentUser.ShopId ?? Guid.Empty;

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<DailyDigest>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ShopId, x.Date }).IsUnique();
            e.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
            e.Property(x => x.UnpaidTotal).HasPrecision(18, 2);
        });

        b.Entity<Shop>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Currency).HasMaxLength(8).IsRequired();
        });

        b.Entity<User>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(120).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(256).IsRequired();
        });

        b.Entity<ShopMember>(e =>
        {
            e.HasKey(x => new { x.ShopId, x.UserId });
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.Shop).WithMany(s => s.Members).HasForeignKey(x => x.ShopId);
            e.HasOne(x => x.User).WithMany(u => u.Memberships).HasForeignKey(x => x.UserId);
        });

        b.Entity<Product>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Sku).HasMaxLength(32).IsRequired();
            e.Property(x => x.NameAr).HasMaxLength(200).IsRequired();
            e.Property(x => x.NameEn).HasMaxLength(200);
            e.Property(x => x.Unit).HasMaxLength(24);
            e.Property(x => x.CostPrice).HasPrecision(18, 2);
            e.Property(x => x.SalePrice).HasPrecision(18, 2);
            e.HasIndex(x => new { x.ShopId, x.Sku }).IsUnique();
            e.Property(x => x.Version).IsRowVersion();
            e.HasQueryFilter(x => x.ShopId == CurrentShopId);
        });

        b.Entity<Customer>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Phone).HasMaxLength(32);
            e.HasIndex(x => new { x.ShopId, x.Phone });
            e.HasQueryFilter(x => x.ShopId == CurrentShopId);
        });

        b.Entity<Invoice>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Subtotal).HasPrecision(18, 2);
            e.Property(x => x.Discount).HasPrecision(18, 2);
            e.Property(x => x.Total).HasPrecision(18, 2);
            e.Property(x => x.PaidAmount).HasPrecision(18, 2);
            e.Property(x => x.IdempotencyKey).HasMaxLength(80);
            e.HasIndex(x => new { x.ShopId, x.Number }).IsUnique();
            e.HasIndex(x => new { x.ShopId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.ShopId, x.IssuedAt });
            e.HasIndex(x => new { x.ShopId, x.Status });
            e.HasIndex(x => new { x.ShopId, x.CustomerId });
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId);
            e.HasQueryFilter(x => x.ShopId == CurrentShopId);
        });

        b.Entity<InvoiceLine>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Description).HasMaxLength(240).IsRequired();
            e.Property(x => x.UnitPrice).HasPrecision(18, 2);
            e.Property(x => x.LineTotal).HasPrecision(18, 2);
            e.HasOne(x => x.Invoice).WithMany(i => i.Lines).HasForeignKey(x => x.InvoiceId);
            e.HasQueryFilter(x => x.Invoice!.ShopId == CurrentShopId);
        });

        b.Entity<Payment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.Invoice).WithMany(i => i.Payments).HasForeignKey(x => x.InvoiceId);
            e.HasQueryFilter(x => x.ShopId == CurrentShopId);
        });

        b.Entity<StockMovement>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Reason).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ReferenceType).HasMaxLength(32);
            e.Property(x => x.Note).HasMaxLength(240);
            e.HasIndex(x => new { x.ShopId, x.ProductId, x.CreatedAt });
            e.HasIndex(x => new { x.ReferenceType, x.ReferenceId, x.ProductId, x.Reason }).IsUnique();
            e.HasQueryFilter(x => x.ShopId == CurrentShopId);
        });

        b.Entity<RefreshToken>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany(u => u.RefreshTokens).HasForeignKey(x => x.UserId);
        });

        b.Entity<ShopCounter>(e =>
        {
            e.HasKey(x => x.ShopId);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(64).IsRequired();
            e.Property(x => x.Entity).HasMaxLength(64).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
            e.HasIndex(x => new { x.ShopId, x.At });
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in ChangeTracker.Entries<Product>())
        {
            if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
