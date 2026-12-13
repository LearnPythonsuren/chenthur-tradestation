using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TradeStation.Application.Abstractions;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Infrastructure.Persistence;

/// <summary>Used only by `dotnet ef` to build migrations. Never connects with real credentials.</summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Database=tradestation_design;Username=design;Password=design";
        var options = new DbContextOptionsBuilder<AppDbContext>();
        DependencyInjection.ConfigureDbContext(options, connection);
        return new AppDbContext(options.Options, new SystemRequestContext());
    }
}

/// <summary>A request context with no user or tenant: tenant-filtered sets return nothing.</summary>
public sealed class SystemRequestContext : IRequestContext
{
    public Guid? UserId => null;

    public Guid? TenantId => null;

    public TenantRole? TenantRole => null;

    public PlatformRole PlatformRole => PlatformRole.None;

    public Guid? SessionId => null;

    public IReadOnlyList<string> AuthMethods => [];

    public string CorrelationId { get; init; } = "system";

    public string? IpAddress => null;

    public string? UserAgent => null;
}
