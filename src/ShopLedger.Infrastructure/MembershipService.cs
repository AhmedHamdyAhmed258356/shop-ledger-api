using Microsoft.EntityFrameworkCore;
using ShopLedger.Domain;

namespace ShopLedger.Infrastructure;

/// <summary>
/// Tenancy and role come from the signed token, and are checked against the membership row
/// before any query runs. The global query filter is the second layer, not the defence.
/// </summary>
public sealed class MembershipService
{
    private readonly AppDbContext _db;

    public MembershipService(AppDbContext db) => _db = db;

    public async Task<MemberContext> RequireAsync(ICurrentUser user, CancellationToken ct)
    {
        if (user.UserId is null || user.ShopId is null)
        {
            throw AppException.Unauthorized();
        }

        var member = await _db.ShopMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.UserId == user.UserId && m.ShopId == user.ShopId, ct)
            ?? throw AppException.Forbidden("You are not a member of this shop.");

        if (user.Role is not null && user.Role != member.Role)
        {
            throw AppException.Forbidden("Your role changed since you signed in. Sign in again.");
        }

        return new MemberContext(member.UserId, member.ShopId, member.Role);
    }
}

public readonly record struct MemberContext(Guid UserId, Guid ShopId, ShopRole Role)
{
    public bool IsOwner => Role == ShopRole.Owner;

    public void RequireOwner()
    {
        if (!IsOwner)
        {
            throw AppException.Forbidden("Only the shop owner can do this.");
        }
    }
}
