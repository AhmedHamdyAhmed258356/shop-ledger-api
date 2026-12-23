using Microsoft.AspNetCore.Mvc;
using ShopLedger.Domain;
using ShopLedger.Infrastructure.Catalog;
using ShopLedger.Infrastructure.Invoices;

namespace ShopLedger.Api.Endpoints;

public static class InvoiceEndpoints
{
    public static IEndpointRouteBuilder MapInvoiceEndpoints(this IEndpointRouteBuilder app)
    {
        var invoices = app.MapGroup("/api/invoices").WithTags("Invoices").RequireAuthorization();

        invoices.MapPost("", async (
                CreateInvoiceRequest request,
                [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
                InvoiceService service,
                ICurrentUser user,
                CancellationToken ct) =>
            {
                var invoice = await service.CreateAsync(request, idempotencyKey, user, ct);
                return Results.Created($"/api/invoices/{invoice.Id}", invoice);
            })
            .WithName("CreateInvoice")
            .WithSummary("Create an invoice. Send an Idempotency-Key header to make retries safe.")
            .Produces<InvoiceDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        invoices.MapGet("", async (
                DateTimeOffset? from,
                DateTimeOffset? to,
                InvoiceStatus? status,
                Guid? customerId,
                int? page,
                int? pageSize,
                InvoiceService service,
                ICurrentUser user,
                CancellationToken ct) =>
            {
                var result = await service.ListAsync(from, to, status, customerId, page is null or < 1 ? 1 : page.Value, pageSize is null or < 1 or > 100 ? 20 : pageSize.Value, user, ct);
                return Results.Ok(result);
            })
            .WithName("ListInvoices")
            .WithSummary("Paged invoices, newest first. Filter by date, status or customer.")
            .Produces<PagedResult<InvoiceDto>>();

        invoices.MapGet("/{id:guid}", async (Guid id, InvoiceService service, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await service.GetAsync(id, user, ct)))
            .WithName("GetInvoice")
            .Produces<InvoiceDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        invoices.MapPost("/{id:guid}/payments", async (Guid id, PaymentRequest request, InvoiceService service, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await service.AddPaymentAsync(id, request, user, ct)))
            .WithName("AddPayment")
            .WithSummary("Record a payment. The invoice becomes PartiallyPaid or Paid; overpayment is refused.")
            .Produces<InvoiceDto>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        invoices.MapPost("/{id:guid}/void", async (Guid id, InvoiceService service, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await service.VoidAsync(id, user, ct)))
            .WithName("VoidInvoice")
            .WithSummary("Void an invoice and return its stock. Refused once anything has been paid.")
            .Produces<InvoiceDto>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
