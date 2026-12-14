using Microsoft.EntityFrameworkCore;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Licensing;
using TradeStation.Domain.MarketData;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Abstractions;

/// <summary>
/// Unit of work over the transactional store. Tenant-owned sets carry a global query filter
/// bound to the current request's tenant (fail-closed: no tenant, no rows). Cross-tenant code
/// paths (sign-in, platform admin) must opt out explicitly with IgnoreQueryFilters().
/// </summary>
public interface IAppDbContext
{
    DbSet<Tenant> Tenants { get; }

    DbSet<User> Users { get; }

    DbSet<TenantUser> TenantUsers { get; }

    DbSet<RefreshToken> RefreshTokens { get; }

    DbSet<UserToken> UserTokens { get; }

    DbSet<MfaRecoveryCode> MfaRecoveryCodes { get; }

    DbSet<Plan> Plans { get; }

    DbSet<Licence> Licences { get; }

    DbSet<AuditEvent> AuditEvents { get; }

    /// <summary>Provider catalogue. Global (not tenant-owned).</summary>
    DbSet<Provider> Providers { get; }

    DbSet<ProviderConnection> ProviderConnections { get; }

    DbSet<ProviderEntitlement> ProviderEntitlements { get; }

    /// <summary>Venues. Global reference data.</summary>
    DbSet<Exchange> Exchanges { get; }

    /// <summary>Canonical instruments. Global reference data; callers filter by the tenant's entitlements.</summary>
    DbSet<Instrument> Instruments { get; }

    DbSet<ProviderInstrumentMapping> ProviderInstrumentMappings { get; }

    DbSet<InstrumentMasterSync> InstrumentMasterSyncs { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    bool IsUniqueViolation(DbUpdateException exception);
}
