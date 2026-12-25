using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Serilog;
using ShopLedger.Api;
using ShopLedger.Api.Endpoints;
using ShopLedger.Domain;
using ShopLedger.Infrastructure;
using ShopLedger.Infrastructure.Auth;
using ShopLedger.Infrastructure.Telemetry;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, _, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddShopLedgerTelemetry(builder.Configuration, "shop-ledger-api");
builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddAspNetCoreInstrumentation());
builder.Services.AddScoped<AuthService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var jwt = DependencyInjection.BuildJwtOptions(builder.Configuration, builder.Environment);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.Name
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("OwnerOnly", policy => policy.RequireRole(nameof(ShopRole.Owner)));
});

var authPermitLimit = builder.Configuration.GetValue("RateLimit:AuthPermitLimit", 10);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = authPermitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Shop Ledger API",
        Version = "v1",
        Description = "Accounts, stock, invoices and payments for a small shop. Demo accounts are in the README."
    });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the accessToken returned by POST /api/auth/login."
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = new List<string>()
    });
});

// The queue is optional: without REDIS_URL the API still serves everything except asking the
// worker to run a digest, and says so plainly instead of pretending.
var redisUrl = builder.Configuration["REDIS_URL"] ?? builder.Configuration.GetConnectionString("Redis");
if (!string.IsNullOrWhiteSpace(redisUrl))
{
    builder.Services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(
        _ => StackExchange.Redis.ConnectionMultiplexer.Connect(redisUrl));
    builder.Services.AddSingleton<ShopLedger.Infrastructure.Jobs.DigestQueue>();
}

var app = builder.Build();

app.UseSerilogRequestLogging();
app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/swagger/v1/swagger.json", "Shop Ledger API v1");
    options.DocumentTitle = "Shop Ledger API";
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => Results.Ok(new
{
    name = "Shop Ledger API",
    docs = "/swagger",
    health = "/health",
    demo = "POST /api/auth/login with demo@shopledger.dev / Demo@12345"
}));

app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
{
    try
    {
        return await db.Database.CanConnectAsync(ct)
            ? Results.Ok(new { status = "ok" })
            : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
    catch
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }
});

app.MapGet("/ready", async (AppDbContext db, IConfiguration config, CancellationToken ct) =>
{
    var checks = new Dictionary<string, string>();
    var ready = true;

    try
    {
        var canConnect = await db.Database.CanConnectAsync(ct);
        checks["postgres"] = canConnect ? "ok" : "unreachable";
        ready = ready && canConnect;
    }
    catch (Exception)
    {
        checks["postgres"] = "unreachable";
        ready = false;
    }

    // Redis arrives with the worker. Until it is configured, say so rather than pretend.
    var redis = config["REDIS_URL"] ?? config.GetConnectionString("Redis");
    checks["redis"] = string.IsNullOrWhiteSpace(redis) ? "not configured" : "configured";

    return ready
        ? Results.Ok(new { status = "ready", checks })
        : Results.Json(new { status = "not ready", checks }, statusCode: StatusCodes.Status503ServiceUnavailable);
})
    .WithName("Ready")
    .WithSummary("Readiness: the dependencies this instance needs to serve traffic.")
    .Produces(StatusCodes.Status200OK)
    .Produces(StatusCodes.Status503ServiceUnavailable);

app.MapAuthEndpoints();
app.MapDigestEndpoints();
app.MapCatalogEndpoints();
app.MapInvoiceEndpoints();

await PrepareDatabaseAsync(app);

app.Run();

static async Task PrepareDatabaseAsync(WebApplication app)
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

    for (var attempt = 1; attempt <= 5; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            break;
        }
        catch (Exception ex) when (attempt < 5)
        {
            logger.LogWarning(ex, "Database not ready (attempt {Attempt}). Retrying in 3 seconds.", attempt);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }

    if (app.Configuration.GetValue<bool>("Seed:Demo"))
    {
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var seeded = await DemoSeeder.SeedAsync(db, hasher);
        logger.LogInformation(seeded ? "Demo shop seeded." : "Demo shop already present, nothing seeded.");
    }
}

public partial class Program;
