using ShopLedger.Domain;
using ShopLedger.Infrastructure.Auth;

namespace ShopLedger.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("Auth");

        group.MapPost("/register", async (RegisterRequest request, AuthService auth, CancellationToken ct) =>
                Results.Created("/api/auth/me", await auth.RegisterAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .WithName("Register")
            .WithSummary("Create an account and its shop")
            .Produces<AuthResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", async (LoginRequest request, AuthService auth, CancellationToken ct) =>
                Results.Ok(await auth.LoginAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .WithName("Login")
            .WithSummary("Sign in and receive an access token plus a refresh token")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/refresh", async (RefreshRequest request, AuthService auth, CancellationToken ct) =>
                Results.Ok(await auth.RefreshAsync(request, ct)))
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .WithName("Refresh")
            .WithSummary("Rotate a refresh token. Reusing a spent token revokes the family.")
            .Produces<AuthResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/logout", async (RefreshRequest request, AuthService auth, CancellationToken ct) =>
            {
                await auth.LogoutAsync(request, ct);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .WithName("Logout")
            .WithSummary("Revoke a refresh token");

        group.MapGet("/me", async (AuthService auth, ICurrentUser user, CancellationToken ct) =>
                Results.Ok(await auth.MeAsync(user, ct)))
            .RequireAuthorization()
            .WithName("Me")
            .WithSummary("The signed-in user and the shop they belong to")
            .Produces<UserDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return app;
    }
}
