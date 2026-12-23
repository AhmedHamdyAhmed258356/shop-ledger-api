using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ShopLedger.Infrastructure.Auth;
using Xunit;

namespace ShopLedger.Tests;

[Collection("api")]
public sealed class AuthTests
{
    private readonly HttpClient _client;

    public AuthTests(ApiFixture fixture) => _client = fixture.Factory.CreateClient();

    [Fact]
    public async Task Login_with_the_seeded_demo_account_returns_a_token_and_the_shop()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("demo@shopledger.dev", "Demo@12345"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrWhiteSpace(auth!.AccessToken));
        Assert.Equal("Owner", auth.User.Role);
        Assert.Equal("بقالة النور - سموحة", auth.User.ShopName);
    }

    [Fact]
    public async Task Login_with_a_wrong_password_returns_401_and_no_token()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("demo@shopledger.dev", "not-the-password"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(401, problem.GetProperty("status").GetInt32());
        Assert.False(problem.TryGetProperty("accessToken", out _));
    }

    [Fact]
    public async Task Me_without_a_token_returns_401()
    {
        var response = await _client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_with_a_token_returns_the_signed_in_user()
    {
        var auth = await Login();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new("Bearer", auth.AccessToken);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<UserDto>();
        Assert.Equal("demo@shopledger.dev", me!.Email);
    }

    [Fact]
    public async Task Register_with_an_invalid_payload_returns_400_with_field_errors()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("not-an-email", "short", "", ""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("Email", out _));
        Assert.True(errors.TryGetProperty("Password", out _));
    }

    [Fact]
    public async Task Register_with_an_existing_email_returns_409()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("demo@shopledger.dev", "Another@12345", "Someone", "Another shop"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_reusing_the_spent_one_revokes_the_family()
    {
        var auth = await Login();

        var first = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(auth.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var rotated = await first.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.NotNull(rotated);

        var replay = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(auth.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var afterReplay = await _client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(rotated!.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, afterReplay.StatusCode);
    }

    private async Task<AuthResponse> Login()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest("demo@shopledger.dev", "Demo@12345"));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }
}
