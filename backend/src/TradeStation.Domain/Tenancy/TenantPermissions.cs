namespace TradeStation.Domain.Tenancy;

/// <summary>
/// What each tenant role may do. Authorization is always enforced server-side from this table;
/// the UI only mirrors it.
/// </summary>
public static class TenantPermissions
{
    public static bool CanManageTenant(TenantRole role) => role == TenantRole.TenantOwner;

    public static bool CanManageLicenceDevices(TenantRole role) =>
        role is TenantRole.TenantOwner or TenantRole.IndividualClient;

    /// <summary>Add, test, connect, disconnect and delete market-data provider connections and their credentials.</summary>
    public static bool CanManageDataConnections(TenantRole role) =>
        role is TenantRole.TenantOwner or TenantRole.IndividualClient;

    public static bool CanViewAudit(TenantRole role) => role == TenantRole.TenantOwner;

    public static bool CanRead(TenantRole role) => true;
}
