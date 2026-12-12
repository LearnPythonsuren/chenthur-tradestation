namespace TradeStation.Domain.Tenancy;

/// <summary>Membership of a user in a tenant, with the role they hold there.</summary>
public sealed class TenantUser
{
    private TenantUser()
    {
    }

    public TenantUser(Guid tenantId, Guid userId, TenantRole role, DateTimeOffset now)
    {
        TenantId = tenantId;
        UserId = userId;
        Role = role;
        Status = MembershipStatus.Active;
        CreatedAt = now;
    }

    public Guid TenantId { get; private set; }

    public Guid UserId { get; private set; }

    public TenantRole Role { get; private set; }

    public MembershipStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public Tenant? Tenant { get; private set; }

    public void ChangeRole(TenantRole role) => Role = role;

    public void Disable() => Status = MembershipStatus.Disabled;
}
