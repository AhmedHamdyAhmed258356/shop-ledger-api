using ShopLedger.Domain;

namespace ShopLedger.Domain;

public interface ICurrentUser
{
    Guid? UserId { get; }
    Guid? ShopId { get; }
    ShopRole? Role { get; }
    bool IsAuthenticated { get; }
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string passwordHash, string password);
}

public interface ITokenService
{
    (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(User user, Guid shopId, ShopRole role);
    string CreateRefreshToken();
    string HashRefreshToken(string token);
}

public sealed class AppException : Exception
{
    public AppException(int statusCode, string title, string detail) : base(detail)
    {
        StatusCode = statusCode;
        Title = title;
    }

    public int StatusCode { get; }
    public string Title { get; }

    public static AppException Unauthorized(string detail = "The email or password is incorrect.")
        => new(401, "Unauthorized", detail);

    public static AppException Forbidden(string detail)
        => new(403, "Forbidden", detail);

    public static AppException NotFound(string detail)
        => new(404, "Not found", detail);

    public static AppException Conflict(string detail)
        => new(409, "Conflict", detail);
}
