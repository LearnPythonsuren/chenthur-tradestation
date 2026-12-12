namespace TradeStation.Domain.Tenancy;

public enum TenantType
{
    Individual = 0,
    Organization = 1,
}

public enum DeploymentMode
{
    Cloud = 0,
    Local = 1,
    Hybrid = 2,
}

public enum TenantStatus
{
    Active = 0,
    Suspended = 1,
    Closed = 2,
}

/// <summary>Roles a user holds inside one tenant (spec §1.4).</summary>
public enum TenantRole
{
    TenantOwner = 0,
    IndividualClient = 1,
    Trader = 2,
    StrategyOperator = 3,
    ReadOnly = 4,
}

public enum MembershipStatus
{
    Active = 0,
    Invited = 1,
    Disabled = 2,
}
