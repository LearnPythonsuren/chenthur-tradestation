using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TradeStation.Application.Admin;
using TradeStation.Application.Auth;
using TradeStation.Application.Common;
using TradeStation.Application.Licensing;
using TradeStation.Application.MarketData;
using TradeStation.Application.Tenancy;
using TradeStation.Application.Validation;

namespace TradeStation.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAuditLog, AuditLog>();
        services.AddScoped<SessionIssuer>();
        services.AddScoped<AuthService>();
        services.AddScoped<MfaService>();
        services.AddScoped<LicenceProvisioning>();
        services.AddScoped<IEntitlementService, EntitlementService>();
        services.AddScoped<LicenceService>();
        services.AddScoped<TenantService>();
        services.AddScoped<PlatformAdminService>();
        services.AddSingleton<ProviderCredentialVault>();
        services.AddScoped<ProviderConnectionService>();
        services.AddScoped<MarketAccessService>();
        services.AddScoped<InstrumentService>();
        services.AddValidatorsFromAssemblyContaining<RegisterRequestValidator>(ServiceLifetime.Singleton);
        return services;
    }
}
