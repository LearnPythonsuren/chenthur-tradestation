using Microsoft.EntityFrameworkCore;
using Npgsql;
using TradeStation.Application.Abstractions;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Licensing;
using TradeStation.Domain.MarketData;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, IRequestContext requestContext)
    : DbContext(options), IAppDbContext
{
    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<User> Users => Set<User>();

    public DbSet<TenantUser> TenantUsers => Set<TenantUser>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<UserToken> UserTokens => Set<UserToken>();

    public DbSet<MfaRecoveryCode> MfaRecoveryCodes => Set<MfaRecoveryCode>();

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<Licence> Licences => Set<Licence>();

    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<Provider> Providers => Set<Provider>();

    public DbSet<ProviderConnection> ProviderConnections => Set<ProviderConnection>();

    public DbSet<ProviderEntitlement> ProviderEntitlements => Set<ProviderEntitlement>();

    public DbSet<Exchange> Exchanges => Set<Exchange>();

    public DbSet<Instrument> Instruments => Set<Instrument>();

    public DbSet<ProviderInstrumentMapping> ProviderInstrumentMappings => Set<ProviderInstrumentMapping>();

    public DbSet<InstrumentMasterSync> InstrumentMasterSyncs => Set<InstrumentMasterSync>();

    /// <summary>
    /// Tenant of the current request. Referenced by the global query filters; EF Core evaluates it per
    /// query, so one context instance never sees another request's tenant. Null means "no tenant",
    /// which matches no tenant-owned rows (fail closed).
    /// </summary>
    internal Guid? CurrentTenantId => requestContext.TenantId;

    public bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Trigram matching for instrument search ("contains" queries over large instrument lists). pg_trgm is a
        // trusted extension: a database owner can create it without superuser rights.
        modelBuilder.HasPostgresExtension("pg_trgm");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        modelBuilder.Entity<Tenant>().HasQueryFilter(t => t.Id == CurrentTenantId);
        modelBuilder.Entity<TenantUser>().HasQueryFilter(m => m.TenantId == CurrentTenantId);
        modelBuilder.Entity<Licence>().HasQueryFilter(l => l.TenantId == CurrentTenantId);
        modelBuilder.Entity<AuditEvent>().HasQueryFilter(e => e.TenantId != null && e.TenantId == CurrentTenantId);
        modelBuilder.Entity<ProviderConnection>().HasQueryFilter(c => c.TenantId == CurrentTenantId);
        modelBuilder.Entity<ProviderEntitlement>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
    }
}
