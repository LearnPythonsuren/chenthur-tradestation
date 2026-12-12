namespace TradeStation.Domain.Licensing;

public enum BillingPeriod
{
    Monthly = 0,
    Annual = 1,
    Lifetime = 2,
}

/// <summary>Licence status per spec §3.2.</summary>
public enum LicenceStatus
{
    Pending = 0,
    Active = 1,
    Grace = 2,
    Suspended = 3,
    Expired = 4,
    Revoked = 5,
}
