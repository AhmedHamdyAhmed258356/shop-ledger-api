using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure;

/// <summary>Used only by `dotnet ef` so migrations can be generated without starting the API.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=shopledger;Username=postgres;Password=postgres")
            .Options;

        return new AppDbContext(options, new DesignTimeCurrentUser());
    }

    private sealed class DesignTimeCurrentUser : ICurrentUser
    {
        public Guid? UserId => null;
        public Guid? ShopId => null;
        public ShopRole? Role => null;
        public bool IsAuthenticated => false;
    }
}
