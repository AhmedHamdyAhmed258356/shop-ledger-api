using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ShopLedger.Domain;
using ShopLedger.Infrastructure.Auth;

namespace ShopLedger.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var jwt = BuildJwtOptions(configuration, environment);
        services.AddSingleton(jwt);
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<MembershipService>();
        services.AddScoped<ShopLedger.Infrastructure.Catalog.CatalogService>();
        services.AddScoped<ShopLedger.Infrastructure.Invoices.InvoiceService>();

        var connectionString = ResolveConnectionString(configuration, environment);
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(3)));

        return services;
    }

    public static JwtOptions BuildJwtOptions(IConfiguration configuration, IHostEnvironment environment)
    {
        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();
        if (string.IsNullOrWhiteSpace(jwt.SigningKey))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "Jwt:SigningKey is not configured. Set Jwt__SigningKey (32+ characters) in the environment.");
            }

            jwt.SigningKey = "dev-only-signing-key-change-me-0123456789";
        }

        if (jwt.SigningKey.Length < 32)
        {
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 characters.");
        }

        return jwt;
    }

    /// <summary>
    /// Accepts either a normal Npgsql connection string or a postgres:// URL, which is what
    /// Render, Neon and Heroku hand you. Npgsql does not parse the URL form itself.
    /// </summary>
    public static string ResolveConnectionString(IConfiguration configuration, IHostEnvironment environment)
    {
        var raw = configuration.GetConnectionString("Default")
                  ?? Environment.GetEnvironmentVariable("DATABASE_URL");

        if (string.IsNullOrWhiteSpace(raw))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "No database configured. Set ConnectionStrings__Default or DATABASE_URL.");
            }

            return "Host=localhost;Port=5432;Database=shopledger;Username=postgres;Password=postgres";
        }

        return NormalizePostgresUrl(raw);
    }

    public static string NormalizePostgresUrl(string raw)
    {
        raw = raw.Trim();
        if (!raw.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        var uri = new Uri(raw);
        var userInfo = uri.UserInfo.Split(':', 2);
        var builder = new Npgsql.NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Database = uri.AbsolutePath.Trim('/'),
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = userInfo.Length > 1 ? Uri.UnescapeDataString(userInfo[1]) : string.Empty,
            SslMode = Npgsql.SslMode.Require
        };

        return builder.ConnectionString;
    }
}
