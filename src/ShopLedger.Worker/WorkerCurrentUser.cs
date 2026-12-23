using ShopLedger.Domain;

namespace ShopLedger.Worker;

/// <summary>The worker has no signed-in user. Tenancy is applied explicitly by each job instead.</summary>
public sealed class WorkerCurrentUser : ICurrentUser
{
    public Guid? UserId => null;
    public Guid? ShopId => null;
    public ShopRole? Role => null;
    public bool IsAuthenticated => false;
}
