using Microsoft.AspNetCore.Mvc;
using ShopLedger.Domain;
using ShopLedger.Infrastructure.Catalog;

namespace ShopLedger.Api.Endpoints;

public static class CatalogEndpoints
{
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var products = app.MapGroup("/api/products").WithTags("Products").RequireAuthorization();

        products.MapGet("", async ([AsParameters] ProductQuery query, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await catalog.ListProductsAsync(query, user, ct)))
            .WithName("ListProducts")
            .WithSummary("Paged product list: search, sort, low-stock filter")
            .Produces<PagedResult<ProductDto>>();

        products.MapGet("/{id:guid}", async (Guid id, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await catalog.GetProductAsync(id, user, ct)))
            .WithName("GetProduct")
            .Produces<ProductDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        products.MapPost("", async (CreateProductRequest request, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Created("/api/products", await catalog.CreateProductAsync(request, user, ct)))
            .RequireAuthorization("OwnerOnly")
            .WithName("CreateProduct")
            .Produces<ProductDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        products.MapPut("/{id:guid}", async (Guid id, UpdateProductRequest request, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await catalog.UpdateProductAsync(id, request, user, ct)))
            .RequireAuthorization("OwnerOnly")
            .WithName("UpdateProduct")
            .Produces<ProductDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        products.MapDelete("/{id:guid}", async (Guid id, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
            {
                await catalog.DeleteProductAsync(id, user, ct);
                return Results.NoContent();
            })
            .RequireAuthorization("OwnerOnly")
            .WithName("DeleteProduct")
            .WithSummary("Soft delete. Refused while stock remains.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);

        products.MapPost("/{id:guid}/stock", async (Guid id, StockAdjustmentRequest request, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await catalog.AdjustStockAsync(id, request, user, ct)))
            .WithName("AdjustStock")
            .WithSummary("Adjust stock with a reason. Refused if it would go below zero.")
            .Produces<ProductDto>()
            .ProducesProblem(StatusCodes.Status409Conflict);

        var customers = app.MapGroup("/api/customers").WithTags("Customers").RequireAuthorization();

        customers.MapGet("", async ([AsParameters] CustomerQuery query, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await catalog.ListCustomersAsync(query, user, ct)))
            .WithName("ListCustomers")
            .Produces<PagedResult<CustomerDto>>();

        customers.MapPost("", async (CreateCustomerRequest request, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Created("/api/customers", await catalog.CreateCustomerAsync(request, user, ct)))
            .WithName("CreateCustomer")
            .Produces<CustomerDto>(StatusCodes.Status201Created);

        customers.MapPut("/{id:guid}", async (Guid id, UpdateCustomerRequest request, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await catalog.UpdateCustomerAsync(id, request, user, ct)))
            .WithName("UpdateCustomer")
            .Produces<CustomerDto>();

        customers.MapDelete("/{id:guid}", async (Guid id, CatalogService catalog, ICurrentUser user, CancellationToken ct) =>
            {
                await catalog.DeleteCustomerAsync(id, user, ct);
                return Results.NoContent();
            })
            .RequireAuthorization("OwnerOnly")
            .WithName("DeleteCustomer")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
