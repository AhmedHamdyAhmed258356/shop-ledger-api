using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;
using ShopLedger.Infrastructure;
using ShopLedger.Infrastructure.Jobs;

namespace ShopLedger.Api.Endpoints;

public static class DigestEndpoints
{
    public static IEndpointRouteBuilder MapDigestEndpoints(this IEndpointRouteBuilder app)
    {
        var digests = app.MapGroup("/api/digests").WithTags("Digests").RequireAuthorization();

        digests.MapGet("/{date}", async (DateOnly date, AppDbContext db, ICurrentUser user, CancellationToken ct) =>
            {
                var digest = await db.DailyDigests
                    .AsNoTracking()
                    .Where(d => d.ShopId == user.ShopId && d.Date == date)
                    .Select(d => new
                    {
                        d.Date,
                        d.LowStockCount,
                        d.UnpaidInvoiceCount,
                        d.UnpaidTotal,
                        d.Payload,
                        d.CreatedAt
                    })
                    .FirstOrDefaultAsync(ct);

                return digest is null ? Results.NotFound() : Results.Ok(digest);
            })
            .WithName("GetDigest")
            .WithSummary("The worker's digest for one day: low stock and unpaid invoices.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);

        digests.MapPost("/run", async (DigestQueue? queue, ICurrentUser user, CancellationToken ct) =>
            {
                if (queue is null)
                {
                    return Results.Problem(
                        title: "Queue not configured",
                        detail: "This instance has no REDIS_URL, so there is no worker to ask.",
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }

                if (user.ShopId is null) return Results.Unauthorized();

                var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));
                await queue.EnqueueAsync(new DigestJobMessage(user.ShopId.Value, today), ct);
                return Results.Accepted($"/api/digests/{today:yyyy-MM-dd}", new { queued = today });
            })
            .RequireAuthorization("OwnerOnly")
            .WithName("RunDigest")
            .WithSummary("Ask the worker to build today's digest now.")
            .Produces(StatusCodes.Status202Accepted)
            .Produces(StatusCodes.Status503ServiceUnavailable);

        return app;
    }
}
