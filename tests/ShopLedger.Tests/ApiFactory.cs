using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace ShopLedger.Tests;

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string SigningKey = "test-signing-key-0123456789-abcdefghijklmnop";

    private readonly PostgresFixture _database;

    public ApiFactory(PostgresFixture database) => _database = database;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:Default", _database.ConnectionString);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("Jwt:Issuer", "shop-ledger");
        builder.UseSetting("Jwt:Audience", "shop-ledger-clients");
        builder.UseSetting("Seed:Demo", "true");
        builder.UseSetting("RateLimit:AuthPermitLimit", "1000");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = _database.ConnectionString,
                ["Jwt:SigningKey"] = SigningKey,
                ["Jwt:Issuer"] = "shop-ledger",
                ["Jwt:Audience"] = "shop-ledger-clients",
                ["Seed:Demo"] = "true"
            });
        });
    }
}
