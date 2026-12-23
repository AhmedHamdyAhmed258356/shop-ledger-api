using FluentValidation;
using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure.Auth;

public sealed class AuthService
{
    private static readonly RegisterRequestValidator RegisterValidator = new();
    private static readonly LoginRequestValidator LoginValidator = new();

    private readonly AppDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly ITokenService _tokens;
    private readonly JwtOptions _jwt;

    public AuthService(AppDbContext db, IPasswordHasher hasher, ITokenService tokens, JwtOptions jwt)
    {
        _db = db;
        _hasher = hasher;
        _tokens = tokens;
        _jwt = jwt;
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        await RegisterValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        if (await _db.Users.AnyAsync(u => u.Email == email, ct))
        {
            throw AppException.Conflict("An account with this email already exists.");
        }

        var user = new User
        {
            Email = email,
            DisplayName = request.DisplayName.Trim(),
            PasswordHash = _hasher.Hash(request.Password)
        };
        var shop = new Shop { Name = request.ShopName.Trim() };

        _db.Users.Add(user);
        _db.Shops.Add(shop);
        _db.ShopMembers.Add(new ShopMember { ShopId = shop.Id, UserId = user.Id, Role = ShopRole.Owner });
        _db.ShopCounters.Add(new ShopCounter { ShopId = shop.Id, NextInvoiceNumber = 1 });

        var (response, _) = Issue(user, shop, ShopRole.Owner);
        await _db.SaveChangesAsync(ct);
        return response;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        await LoginValidator.ValidateAndThrowAsync(request, ct);

        var email = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || !_hasher.Verify(user.PasswordHash, request.Password))
        {
            throw AppException.Unauthorized();
        }

        var (shop, role) = await LoadMembershipAsync(user.Id, ct);
        var (response, _) = Issue(user, shop, role);
        await _db.SaveChangesAsync(ct);
        return response;
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            throw AppException.Unauthorized("A refresh token is required.");
        }

        var hash = _tokens.HashRefreshToken(request.RefreshToken);
        var stored = await _db.RefreshTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (stored is null)
        {
            throw AppException.Unauthorized("The refresh token is not valid.");
        }

        if (stored.RevokedAt is not null)
        {
            var family = await _db.RefreshTokens
                .Where(t => t.UserId == stored.UserId && t.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var token in family)
            {
                token.RevokedAt = DateTimeOffset.UtcNow;
            }

            await _db.SaveChangesAsync(ct);
            throw AppException.Unauthorized("This refresh token has already been used. Sign in again.");
        }

        if (stored.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            throw AppException.Unauthorized("The refresh token has expired.");
        }

        var user = stored.User ?? throw AppException.Unauthorized();
        var (shop, role) = await LoadMembershipAsync(user.Id, ct);

        var (response, issued) = Issue(user, shop, role);
        stored.RevokedAt = DateTimeOffset.UtcNow;
        stored.ReplacedByTokenId = issued.Id;

        await _db.SaveChangesAsync(ct);
        return response;
    }

    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return;
        }

        var hash = _tokens.HashRefreshToken(request.RefreshToken);
        var stored = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null || stored.RevokedAt is not null)
        {
            return;
        }

        stored.RevokedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<UserDto> MeAsync(ICurrentUser currentUser, CancellationToken ct)
    {
        if (currentUser.UserId is null || currentUser.ShopId is null)
        {
            throw AppException.Unauthorized();
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct)
            ?? throw AppException.Unauthorized();
        var shop = await _db.Shops.FirstOrDefaultAsync(s => s.Id == currentUser.ShopId, ct)
            ?? throw AppException.Unauthorized();

        return new UserDto(user.Id, user.Email, user.DisplayName, shop.Id, shop.Name, (currentUser.Role ?? ShopRole.Staff).ToString());
    }

    private async Task<(Shop Shop, ShopRole Role)> LoadMembershipAsync(Guid userId, CancellationToken ct)
    {
        var member = await _db.ShopMembers.FirstOrDefaultAsync(m => m.UserId == userId, ct)
            ?? throw AppException.Forbidden("This account is not attached to a shop yet.");
        var shop = await _db.Shops.FirstOrDefaultAsync(s => s.Id == member.ShopId, ct)
            ?? throw AppException.Forbidden("The shop for this account no longer exists.");

        return (shop, member.Role);
    }

    private (AuthResponse Response, RefreshToken Issued) Issue(User user, Shop shop, ShopRole role)
    {
        var (accessToken, expiresAt) = _tokens.CreateAccessToken(user, shop.Id, role);
        var refreshToken = _tokens.CreateRefreshToken();

        var issued = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = _tokens.HashRefreshToken(refreshToken),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(_jwt.RefreshTokenDays)
        };
        _db.RefreshTokens.Add(issued);

        var seconds = (int)Math.Max(1, (expiresAt - DateTimeOffset.UtcNow).TotalSeconds);
        var dto = new UserDto(user.Id, user.Email, user.DisplayName, shop.Id, shop.Name, role.ToString());

        return (new AuthResponse(accessToken, seconds, refreshToken, dto), issued);
    }
}
