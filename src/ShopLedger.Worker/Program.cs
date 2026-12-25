using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ShopLedger.Domain;
using ShopLedger.Infrastructure;
using ShopLedger.Infrastructure.Jobs;
using ShopLedger.Infrastructure.Telemetry;
using ShopLedger.Worker;
using StackExchange.Redis;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton<ICurrentUser, WorkerCurrentUser>();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
builder.Services.AddScoped<DigestJob>();
builder.Services.AddShopLedgerTelemetry(builder.Configuration, "shop-ledger-worker");

var redisUrl = builder.Configuration["REDIS_URL"]
               ?? builder.Configuration.GetConnectionString("Redis")
               ?? "localhost:6379";

builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisUrl));

builder.Services.AddSingleton<DigestQueue>();
builder.Services.AddHostedService<DigestWorker>();
builder.Services.AddHostedService<DigestScheduler>();

// The API owns the schema: it migrates at startup. The worker deliberately does not, because two
// processes migrating at once race on CREATE TABLE and one of them dies with 42P07. Instead the
// scheduler retries until the schema is there, which also covers the worker starting first.
await builder.Build().RunAsync();
