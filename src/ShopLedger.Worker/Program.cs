using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using ShopLedger.Domain;
using ShopLedger.Infrastructure;
using ShopLedger.Infrastructure.Jobs;
using ShopLedger.Worker;
using StackExchange.Redis;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton<ICurrentUser, WorkerCurrentUser>();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddScoped<DigestJob>();

var redisUrl = builder.Configuration["REDIS_URL"]
               ?? builder.Configuration.GetConnectionString("Redis")
               ?? "localhost:6379";

builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisUrl));

builder.Services.AddSingleton<DigestQueue>();
builder.Services.AddHostedService<DigestWorker>();
builder.Services.AddHostedService<DigestScheduler>();

var host = builder.Build();

// The worker is self-sufficient: it applies migrations itself, so it does not matter whether it
// starts before or after the API. Without this the first query races the API's migration and
// dies with 'relation "Shops" does not exist'.
using (var scope = host.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

await host.RunAsync();
