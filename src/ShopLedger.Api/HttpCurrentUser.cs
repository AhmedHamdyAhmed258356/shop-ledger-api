using System.Security.Claims;
using ShopLedger.Domain;

namespace ShopLedger.Api;

public sealed class HttpCurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;

    public HttpCurrentUser(IHttpContextAccessor accessor) => _accessor = accessor;

    private ClaimsPrincipal? Principal => _accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated ?? false;

    public Guid? UserId => Parse(ClaimTypes.NameIdentifier);

    public Guid? ShopId => Parse("shop_id");

    public ShopRole? Role => Enum.TryParse<ShopRole>(Principal?.FindFirstValue(ClaimTypes.Role), out var role)
        ? role
        : null;

    private Guid? Parse(string claimType)
        => Guid.TryParse(Principal?.FindFirstValue(claimType), out var value) ? value : null;
}
