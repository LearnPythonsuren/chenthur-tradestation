using TradeStation.Domain.Common;

namespace TradeStation.Domain.Tenancy;

public sealed class Tenant
{
    private Tenant()
    {
        Name = string.Empty;
        Timezone = TimeZones.IndiaStandardTime;
    }

    public Tenant(Guid id, string name, TenantType type, DeploymentMode deploymentMode, string timezone, DateTimeOffset now)
    {
        Id = id;
        Name = Guard.NotBlank(name, "Tenant name", 200);
        TenantType = type;
        DeploymentMode = deploymentMode;
        Timezone = TimeZones.Require(timezone);
        Status = TenantStatus.Active;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; }

    public TenantType TenantType { get; private set; }

    public DeploymentMode DeploymentMode { get; private set; }

    public TenantStatus Status { get; private set; }

    public string Timezone { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public bool IsActive => Status == TenantStatus.Active;

    public void Rename(string name, DateTimeOffset now)
    {
        Name = Guard.NotBlank(name, "Tenant name", 200);
        UpdatedAt = now;
    }

    public void ChangeTimezone(string timezone, DateTimeOffset now)
    {
        Timezone = TimeZones.Require(timezone);
        UpdatedAt = now;
    }

    public void Suspend(DateTimeOffset now)
    {
        Status = TenantStatus.Suspended;
        UpdatedAt = now;
    }

    public void Reactivate(DateTimeOffset now)
    {
        Status = TenantStatus.Active;
        UpdatedAt = now;
    }
}
