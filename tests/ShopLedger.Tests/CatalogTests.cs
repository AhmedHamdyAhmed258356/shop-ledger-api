using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ShopLedger.Infrastructure.Auth;
using ShopLedger.Infrastructure.Catalog;
using Xunit;

namespace ShopLedger.Tests;

[Collection("api")]
public sealed class CatalogTests
{
    private readonly HttpClient _client;

    public CatalogTests(ApiFixture fixture) => _client = fixture.Factory.CreateClient();

    [Fact]
    public async Task The_seeded_shop_lists_a_paged_catalogue()
    {
        var token = await Login("demo@shopledger.dev", "Demo@12345");

        var page = await Get<PagedResult<ProductDto>>("/api/products", token);

        Assert.True(page.Total >= 24, $"expected at least the 24 seeded products, got {page.Total}");
        Assert.Equal(20, page.Items.Count);
        Assert.Equal((int)Math.Ceiling(page.Total / 20.0), page.TotalPages);
        var juhayna = await Get<PagedResult<ProductDto>>("/api/products?search=%D8%AC%D9%87%D9%8A%D9%86%D8%A9", token);
        Assert.True(juhayna.Total >= 1, "the seeded catalogue should still contain Juhayna");
    }

    [Fact]
    public async Task Page_size_is_capped_at_one_hundred()
    {
        var token = await Login("demo@shopledger.dev", "Demo@12345");

        var page = await Get<PagedResult<ProductDto>>("/api/products?pageSize=500", token);

        Assert.Equal(100, page.PageSize);
    }

    [Fact]
    public async Task Staff_cannot_create_a_product_but_can_adjust_stock()
    {
        var token = await Login("cashier@shopledger.dev", "Cashier@12345");

        var create = await Post("/api/products", new CreateProductRequest("TST-001", "منتج تجربة", "Test", "piece", 10m, 15m, 5, 2), token);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        var product = (await Get<PagedResult<ProductDto>>("/api/products?pageSize=1", token)).Items[0];
        var adjust = await Post($"/api/products/{product.Id}/stock", new StockAdjustmentRequest(-1, ShopLedger.Domain.StockReason.Adjustment, "test"), token);
        Assert.Equal(HttpStatusCode.OK, adjust.StatusCode);
    }

    [Fact]
    public async Task Owner_creates_a_product_and_it_appears_in_the_list()
    {
        var token = await Login("demo@shopledger.dev", "Demo@12345");
        var sku = $"TST-{Guid.NewGuid():N}"[..12].ToUpperInvariant();

        var created = await Post("/api/products", new CreateProductRequest(sku, "شاي ليبتون 100 فتلة", "Lipton tea 100 bags", "box", 55m, 72m, 12, 4), token);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var found = await Get<PagedResult<ProductDto>>($"/api/products?search={sku}", token);
        Assert.Equal(1, found.Total);
        Assert.Equal("شاي ليبتون 100 فتلة", found.Items[0].NameAr);
    }

    [Fact]
    public async Task Deleting_a_product_that_still_has_stock_returns_409()
    {
        var token = await Login("demo@shopledger.dev", "Demo@12345");
        var product = (await Get<PagedResult<ProductDto>>("/api/products?pageSize=1", token)).Items[0];
        Assert.True(product.StockQty > 0);

        var response = await Send(HttpMethod.Delete, $"/api/products/{product.Id}", null, token);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Another_shop_cannot_see_or_reach_the_seeded_catalogue()
    {
        var ownerToken = await Login("demo@shopledger.dev", "Demo@12345");
        var demoProduct = (await Get<PagedResult<ProductDto>>("/api/products?pageSize=1", ownerToken)).Items[0];

        var email = $"newshop-{Guid.NewGuid():N}@example.com";
        var register = await Post("/api/auth/register", new RegisterRequest(email, "NewShop@12345", "صاحب محل جديد", "بقالة تانية"), null);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var newcomer = await register.Content.ReadFromJsonAsync<AuthResponse>();

        var theirList = await Get<PagedResult<ProductDto>>("/api/products", newcomer!.AccessToken);
        Assert.Equal(0, theirList.Total);

        var reachAcross = await Send(HttpMethod.Get, $"/api/products/{demoProduct.Id}", null, newcomer.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, reachAcross.StatusCode);
    }

    private async Task<string> Login(string email, string password)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        return auth!.AccessToken;
    }

    private async Task<T> Get<T>(string path, string token)
    {
        var response = await Send(HttpMethod.Get, path, null, token);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private Task<HttpResponseMessage> Post(string path, object body, string? token)
        => Send(HttpMethod.Post, path, body, token);

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, string? token)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _client.SendAsync(request);
    }
}
