using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ShopLedger.Domain;
using ShopLedger.Infrastructure.Auth;
using ShopLedger.Infrastructure.Catalog;
using ShopLedger.Infrastructure.Invoices;
using Xunit;

namespace ShopLedger.Tests;

[Collection("api")]
public sealed class InvoiceTests
{
    private readonly HttpClient _client;

    public InvoiceTests(ApiFixture fixture) => _client = fixture.Factory.CreateClient();

    [Fact]
    public async Task Creating_an_invoice_decrements_stock_and_assigns_a_number()
    {
        var token = await Login();
        var product = await CreateProduct(token, stock: 10);

        var invoice = await CreateInvoice(token, product, quantity: 3);

        Assert.Equal("Issued", invoice.Status);
        Assert.True(invoice.Number > 0);
        Assert.Equal(3, invoice.Lines.Single().Quantity);
        Assert.Equal(product.SalePrice * 3, invoice.Total);

        var after = await Get<ProductDto>($"/api/products/{product.Id}", token);
        Assert.Equal(7, after.StockQty);
    }

    [Fact]
    public async Task Selling_more_than_the_shelf_holds_is_refused_with_the_available_quantity()
    {
        var token = await Login();
        var product = await CreateProduct(token, stock: 2);

        var response = await Post("/api/invoices", new CreateInvoiceRequest(null, new[] { new InvoiceLineRequest(product.Id, 5, null) }), token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("has 2 in stock", body);

        var after = await Get<ProductDto>($"/api/products/{product.Id}", token);
        Assert.Equal(2, after.StockQty);
    }

    [Fact]
    public async Task The_same_idempotency_key_returns_the_same_invoice_and_moves_stock_once()
    {
        var token = await Login();
        var product = await CreateProduct(token, stock: 10);
        var key = Guid.NewGuid().ToString("N");

        var first = await Send(HttpMethod.Post, "/api/invoices",
            new CreateInvoiceRequest(null, new[] { new InvoiceLineRequest(product.Id, 2, null) }), token, key);
        var second = await Send(HttpMethod.Post, "/api/invoices",
            new CreateInvoiceRequest(null, new[] { new InvoiceLineRequest(product.Id, 2, null) }), token, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var a = await first.Content.ReadFromJsonAsync<InvoiceDto>();
        var b = await second.Content.ReadFromJsonAsync<InvoiceDto>();
        Assert.Equal(a!.Id, b!.Id);
        Assert.Equal(a.Number, b.Number);

        var after = await Get<ProductDto>($"/api/products/{product.Id}", token);
        Assert.Equal(8, after.StockQty);
    }

    [Fact]
    public async Task Voiding_returns_the_stock_and_a_second_void_is_refused()
    {
        var token = await Login();
        var product = await CreateProduct(token, stock: 5);
        var invoice = await CreateInvoice(token, product, quantity: 2);

        var voided = await Post($"/api/invoices/{invoice.Id}/void", new { }, token);
        Assert.Equal(HttpStatusCode.OK, voided.StatusCode);
        var dto = await voided.Content.ReadFromJsonAsync<InvoiceDto>();
        Assert.Equal("Voided", dto!.Status);

        var afterVoid = await Get<ProductDto>($"/api/products/{product.Id}", token);
        Assert.Equal(5, afterVoid.StockQty);

        var secondVoid = await Post($"/api/invoices/{invoice.Id}/void", new { }, token);
        Assert.Equal(HttpStatusCode.Conflict, secondVoid.StatusCode);

        var stillFive = await Get<ProductDto>($"/api/products/{product.Id}", token);
        Assert.Equal(5, stillFive.StockQty);
    }

    [Fact]
    public async Task Payments_move_the_invoice_to_partially_paid_then_paid_and_block_voiding()
    {
        var token = await Login();
        var product = await CreateProduct(token, stock: 5);
        var invoice = await CreateInvoice(token, product, quantity: 2);

        var part = await Post($"/api/invoices/{invoice.Id}/payments", new PaymentRequest(invoice.Total / 2, PaymentMethod.Cash), token);
        Assert.Equal(HttpStatusCode.OK, part.StatusCode);
        var partial = await part.Content.ReadFromJsonAsync<InvoiceDto>();
        Assert.Equal("PartiallyPaid", partial!.Status);

        var voidAttempt = await Post($"/api/invoices/{invoice.Id}/void", new { }, token);
        Assert.Equal(HttpStatusCode.Conflict, voidAttempt.StatusCode);

        var overpay = await Post($"/api/invoices/{invoice.Id}/payments", new PaymentRequest(invoice.Total, PaymentMethod.Cash), token);
        Assert.Equal(HttpStatusCode.Conflict, overpay.StatusCode);

        var rest = await Post($"/api/invoices/{invoice.Id}/payments", new PaymentRequest(invoice.Total - partial.PaidAmount, PaymentMethod.Wallet), token);
        Assert.Equal(HttpStatusCode.OK, rest.StatusCode);
        var paid = await rest.Content.ReadFromJsonAsync<InvoiceDto>();
        Assert.Equal("Paid", paid!.Status);
        Assert.Equal(invoice.Total, paid.PaidAmount);

        var voidPaid = await Post($"/api/invoices/{invoice.Id}/void", new { }, token);
        Assert.Equal(HttpStatusCode.Conflict, voidPaid.StatusCode);
    }

    [Fact]
    public async Task Two_invoices_racing_for_the_last_unit_produce_exactly_one_sale()
    {
        var token = await Login();
        var product = await CreateProduct(token, stock: 1);

        var body = new CreateInvoiceRequest(null, new[] { new InvoiceLineRequest(product.Id, 1, null) });
        var first = Send(HttpMethod.Post, "/api/invoices", body, token, null);
        var second = Send(HttpMethod.Post, "/api/invoices", body, token, null);
        var responses = await Task.WhenAll(first, second);

        var statuses = responses.Select(r => r.StatusCode).OrderBy(s => s).ToList();
        Assert.Single(statuses.Where(s => s == HttpStatusCode.Created));
        Assert.Single(statuses.Where(s => s == HttpStatusCode.Conflict));

        var after = await Get<ProductDto>($"/api/products/{product.Id}", token);
        Assert.Equal(0, after.StockQty);
    }

    private async Task<ProductDto> CreateProduct(string token, int stock)
    {
        var sku = $"T{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var response = await Post("/api/products",
            new CreateProductRequest(sku, "منتج اختبار الفواتير", "Invoice test product", "piece", 10m, 25m, stock, 1), token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProductDto>())!;
    }

    private async Task<InvoiceDto> CreateInvoice(string token, ProductDto product, int quantity)
    {
        var response = await Post("/api/invoices",
            new CreateInvoiceRequest(null, new[] { new InvoiceLineRequest(product.Id, quantity, null) }), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<InvoiceDto>())!;
    }

    private async Task<string> Login()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("demo@shopledger.dev", "Demo@12345"));
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        return auth!.AccessToken;
    }

    private async Task<T> Get<T>(string path, string token)
    {
        var response = await Send(HttpMethod.Get, path, null, token, null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private Task<HttpResponseMessage> Post(string path, object body, string token)
        => Send(HttpMethod.Post, path, body, token, null);

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, string token, string? idempotencyKey)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request);
    }
}
