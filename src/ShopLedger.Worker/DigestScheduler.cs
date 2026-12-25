using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ShopLedger.Infrastructure;
using ShopLedger.Infrastructure.Jobs;

namespace ShopLedger.Worker;

/// <summary>
/// Enqueues one digest per shop at 02:00 Cairo time, and once at startup so the job is
/// demonstrable without waiting for the small hours.
/// </summary>
public sealed class DigestScheduler : BackgroundService
{
    private static readonly TimeSpan CairoOffset = TimeSpan.FromHours(2);

    private readonly DigestQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DigestScheduler> _logger;

    public DigestScheduler(DigestQueue queue, IServiceScopeFactory scopes, ILogger<DigestScheduler> logger)
    {
        _queue = queue;
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // On a cold stack the worker can start before the API has migrated and seeded, so an
        // empty shop list at startup is retried rather than treated as "nothing to do today".
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                if (await EnqueueTodayAsync(stoppingToken) > 0) break;
            }
            catch (Exception ex)
            {
                // A host that stops on the first transient database error is a host that never
                // recovers; retry instead and log what happened.
                _logger.LogWarning(ex, "Could not enqueue the digest yet (attempt {Attempt}).", attempt + 1);
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = UntilNextRun();
            _logger.LogInformation("Next digest run in {Delay}.", delay);
            await Task.Delay(delay, stoppingToken);
            await EnqueueTodayAsync(stoppingToken);
        }
    }

    private static TimeSpan UntilNextRun()
    {
        var nowCairo = DateTimeOffset.UtcNow + CairoOffset;
        var next = nowCairo.Date.AddDays(1).AddHours(2);
        var delay = next - nowCairo;
        return delay < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : delay;
    }

    private async Task<int> EnqueueTodayAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var shops = await db.Shops.AsNoTracking().Select(s => s.Id).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow + CairoOffset);

        foreach (var shopId in shops)
        {
            await _queue.EnqueueAsync(new DigestJobMessage(shopId, today), ct);
        }

        _logger.LogInformation("Enqueued {Count} digest(s) for {Date}.", shops.Count, today);
        return shops.Count;
    }
}
