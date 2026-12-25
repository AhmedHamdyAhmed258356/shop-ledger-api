using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ShopLedger.Infrastructure.Jobs;
using ShopLedger.Infrastructure.Telemetry;

namespace ShopLedger.Worker;

/// <summary>
/// Consumes the digest queue: one message in flight at a time, acknowledged only after the write
/// commits, and anything a crashed run left in the processing list is put back at startup.
/// </summary>
public sealed class DigestWorker : BackgroundService
{
    private readonly DigestQueue _queue;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DigestWorker> _logger;

    public DigestWorker(DigestQueue queue, IServiceScopeFactory scopes, ILogger<DigestWorker> logger)
    {
        _queue = queue;
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _queue.RequeueStaleAsync();
        _logger.LogInformation("Digest worker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var message = await _queue.ReserveAsync(TimeSpan.FromSeconds(2), stoppingToken);
                if (message is null) continue;

                // Continue the trace that enqueued this message. Without an explicit parent the
                // worker's span would start a new trace of its own and the two halves would never
                // be visible as one request.
                ActivityContext parent = default;
                if (!string.IsNullOrWhiteSpace(message.TraceParent))
                {
                    ActivityContext.TryParse(message.TraceParent, null, out parent);
                }

                using var activity = Telemetry.Source.StartActivity("digest.run", ActivityKind.Consumer, parent);
                activity?.SetTag("shop.id", message.ShopId.ToString());
                activity?.SetTag("digest.date", message.Date.ToString("yyyy-MM-dd"));

                using var scope = _scopes.CreateScope();
                var job = scope.ServiceProvider.GetRequiredService<DigestJob>();

                var written = await job.RunAsync(message, stoppingToken);
                activity?.SetTag("digest.written", written);
                await _queue.AcknowledgeAsync(message);

                _logger.LogInformation(
                    "Digest {Date} for shop {ShopId}: {Result}.",
                    message.Date,
                    message.ShopId,
                    written ? "written" : "already present");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Digest job failed; the message stays in the processing list and will be requeued.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
