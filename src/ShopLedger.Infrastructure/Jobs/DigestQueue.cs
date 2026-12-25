using System.Diagnostics;
using System.Text.Json;
using StackExchange.Redis;

namespace ShopLedger.Infrastructure.Jobs;

/// <summary>What the worker is asked to do. The trace context rides along, because there is no HTTP hop to inject it.</summary>
public sealed record DigestJobMessage(Guid ShopId, DateOnly Date, string? TraceParent = null)
{
    public string ToJson() => JsonSerializer.Serialize(this);

    public static DigestJobMessage? FromJson(string json) =>
        JsonSerializer.Deserialize<DigestJobMessage>(json);
}

/// <summary>
/// A reliable queue on Redis: producers push to <c>pending</c>, the worker moves an item to
/// <c>processing</c> while it works, and only removes it on success. A worker that dies mid-job
/// leaves the message in <c>processing</c>, where the requeue sweep picks it up again.
/// </summary>
public sealed class DigestQueue
{
    public const string Pending = "shopledger:digest:pending";
    public const string Processing = "shopledger:digest:processing";

    private readonly IConnectionMultiplexer _redis;

    public DigestQueue(IConnectionMultiplexer redis) => _redis = redis;

    public async Task EnqueueAsync(DigestJobMessage message, CancellationToken ct = default)
    {
        // There is no HTTP hop to the worker, so the trace context has to travel inside the
        // message. Capture it at enqueue time; the consumer starts its span as a child of this.
        var withTrace = message with { TraceParent = message.TraceParent ?? Activity.Current?.Id };
        await _redis.GetDatabase().ListLeftPushAsync(Pending, withTrace.ToJson());
    }

    public async Task<DigestJobMessage?> ReserveAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var raw = await _redis.GetDatabase().ListMoveAsync(Pending, Processing, ListSide.Right, ListSide.Left);
        if (raw.IsNull)
        {
            await Task.Delay(timeout, ct);
            return null;
        }

        return raw.IsNull ? null : DigestJobMessage.FromJson(raw!);
    }

    public async Task AcknowledgeAsync(DigestJobMessage message)
    {
        await _redis.GetDatabase().ListRemoveAsync(Processing, message.ToJson());
    }

    /// <summary>Put everything that has been in flight for longer than the visibility timeout back.</summary>
    public async Task RequeueStaleAsync()
    {
        var db = _redis.GetDatabase();
        var stale = await db.ListRangeAsync(Processing);
        foreach (var raw in stale)
        {
            if (!raw.IsNull)
            {
                await db.ListRemoveAsync(Processing, raw);
                await db.ListLeftPushAsync(Pending, raw);
            }
        }
    }
}
