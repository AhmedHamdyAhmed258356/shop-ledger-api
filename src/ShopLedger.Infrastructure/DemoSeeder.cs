using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure;

/// <summary>Seeds one realistic Egyptian mini-market so the API is never empty on first open.</summary>
public static class DemoSeeder
{
    public const string OwnerEmail = "demo@shopledger.dev";
    public const string OwnerPassword = "Demo@12345";
    public const string StaffEmail = "cashier@shopledger.dev";
    public const string StaffPassword = "Cashier@12345";

    public static async Task<bool> SeedAsync(AppDbContext db, IPasswordHasher hasher, CancellationToken ct = default)
    {
        if (await db.Shops.AnyAsync(ct))
        {
            return false;
        }

        var shop = new Shop { Name = "بقالة النور - سموحة", Currency = "EGP" };
        var owner = new User
        {
            Email = OwnerEmail,
            DisplayName = "أحمد حمدي",
            PasswordHash = hasher.Hash(OwnerPassword)
        };
        var staff = new User
        {
            Email = StaffEmail,
            DisplayName = "محمود الكاشير",
            PasswordHash = hasher.Hash(StaffPassword)
        };

        db.Shops.Add(shop);
        db.Users.AddRange(owner, staff);
        db.ShopCounters.Add(new ShopCounter { ShopId = shop.Id, NextInvoiceNumber = 1 });

        db.ShopMembers.AddRange(
            new ShopMember { ShopId = shop.Id, UserId = owner.Id, Role = ShopRole.Owner },
            new ShopMember { ShopId = shop.Id, UserId = staff.Id, Role = ShopRole.Staff });

        var products = new (string Sku, string Ar, string En, string Unit, decimal Cost, decimal Sale, int Stock, int Reorder)[]
        {
            ("DAI-001", "لبن جهينة كامل الدسم 1 لتر", "Juhayna full milk 1L", "carton", 42m, 48m, 60, 15),
            ("DAI-002", "جبنة دمياطي 500 جم", "Damietta cheese 500g", "piece", 95m, 115m, 25, 8),
            ("DAI-003", "جبنة رومي 250 جم", "Roumy cheese 250g", "piece", 90m, 110m, 18, 6),
            ("EGG-001", "بيض بلدي - طبق 30", "Farm eggs tray of 30", "tray", 165m, 190m, 18, 6),
            ("GRO-001", "أرز مصري 1 كجم", "Egyptian rice 1kg", "kg", 28m, 34m, 80, 20),
            ("GRO-002", "سكر 1 كجم", "Sugar 1kg", "kg", 32m, 38m, 70, 20),
            ("GRO-003", "مكرونة الملكة 400 جم", "El Malika pasta 400g", "pack", 12m, 16m, 120, 30),
            ("GRO-004", "فول مدمس معلب 400 جم", "Canned fava beans 400g", "can", 18m, 24m, 65, 20),
            ("OIL-001", "زيت عافية 1 لتر", "Afia oil 1L", "bottle", 95m, 110m, 45, 12),
            ("OIL-002", "زيت ذرة 1.5 لتر", "Corn oil 1.5L", "bottle", 130m, 150m, 20, 8),
            ("BEV-001", "شاي العروسة 250 جم", "El Arosa tea 250g", "pack", 55m, 68m, 40, 12),
            ("BEV-002", "نسكافيه جولد 100 جم", "Nescafe Gold 100g", "jar", 140m, 165m, 22, 6),
            ("BEV-003", "عصير جهينة مانجو 1 لتر", "Juhayna mango juice 1L", "carton", 28m, 35m, 40, 12),
            ("BEV-004", "مياه معدنية 1.5 لتر", "Mineral water 1.5L", "bottle", 5m, 7m, 150, 40),
            ("CAN-001", "صلصة طماطم 320 جم", "Tomato paste 320g", "can", 14m, 19m, 90, 24),
            ("CAN-002", "تونة صن شاين 140 جم", "Sunshine tuna 140g", "can", 55m, 70m, 30, 10),
            ("SNK-001", "بسكويت شاي 200 جم", "Tea biscuits 200g", "pack", 10m, 14m, 100, 25),
            ("SNK-002", "شيبسي عائلي", "Family chips", "pack", 8m, 12m, 130, 30),
            ("HOM-001", "صابون سائل 1 لتر", "Liquid soap 1L", "bottle", 45m, 58m, 20, 8),
            ("HOM-002", "مسحوق غسيل 1 كجم", "Washing powder 1kg", "pack", 60m, 75m, 25, 8),
            ("HOM-003", "حفاضات بيبي جوي 30", "BabyJoy diapers 30", "pack", 130m, 155m, 15, 5),
            ("PAN-001", "طحينة 400 جم", "Tahini 400g", "jar", 40m, 52m, 22, 6),
            ("PAN-002", "عسل نحل 500 جم", "Honey 500g", "jar", 120m, 150m, 10, 4),
            ("PAN-003", "بن تركي 250 جم", "Turkish coffee 250g", "pack", 70m, 90m, 18, 6)
        };

        foreach (var p in products)
        {
            db.Products.Add(new Product
            {
                ShopId = shop.Id,
                Sku = p.Sku,
                NameAr = p.Ar,
                NameEn = p.En,
                Unit = p.Unit,
                CostPrice = p.Cost,
                SalePrice = p.Sale,
                StockQty = p.Stock,
                ReorderLevel = p.Reorder
            });
        }

        var customers = new (string Name, string Phone)[]
        {
            ("بوفيه رجب - سموحة", "01001234567"),
            ("كافيتريا الحرمين", "01112345678"),
            ("مطعم أبو حاتم", "01223456789"),
            ("ميني ماركت الصفا", "01098765432"),
            ("سوبر ماركت المدينة", "01187654321"),
            ("بيت أحمد حمدي", "01002725803")
        };

        foreach (var c in customers)
        {
            db.Customers.Add(new Customer { ShopId = shop.Id, Name = c.Name, Phone = c.Phone });
        }

        await db.SaveChangesAsync(ct);
        return true;
    }
}
