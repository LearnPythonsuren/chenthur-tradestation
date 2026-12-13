using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Licensing;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Tenancy;
using TradeStation.Infrastructure.Security;

namespace TradeStation.Api.Hosting;

internal static class Policies
{
    public const string TenantMember = "tenant-member";
    public const string TenantOwner = "tenant-owner";
    public const string LicenceDeviceManager = "licence-device-manager";
    public const string DataConnectionManager = "data-connection-manager";
    public const string PlatformOwner = "platform-owner";

    public static IServiceCollection AddTradeStationAuthorization(this IServiceCollection services, IConfiguration configuration)
    {
        var requireAdminMfa = configuration.GetValue($"{AdminOptions.Section}:RequireMfa", true);
        services.AddAuthorizationBuilder()
            // Secure by default: every endpoint requires a valid access token unless it opts out.
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(TenantMember, p => p.RequireAuthenticatedUser()
                .RequireClaim(JwtTokenIssuer.ClaimTenant)
                .RequireClaim(JwtTokenIssuer.ClaimTenantRole, Enum.GetNames<TenantRole>()))
            .AddPolicy(TenantOwner, p => p.RequireAuthenticatedUser()
                .RequireClaim(JwtTokenIssuer.ClaimTenant)
                .RequireClaim(JwtTokenIssuer.ClaimTenantRole, nameof(TenantRole.TenantOwner)))
            .AddPolicy(LicenceDeviceManager, p => p.RequireAuthenticatedUser()
                .RequireClaim(JwtTokenIssuer.ClaimTenant)
                .RequireAssertion(c => Enum.TryParse<TenantRole>(c.User.FindFirst(JwtTokenIssuer.ClaimTenantRole)?.Value, out var r)
                                       && TenantPermissions.CanManageLicenceDevices(r)))
            .AddPolicy(DataConnectionManager, p => p.RequireAuthenticatedUser()
                .RequireClaim(JwtTokenIssuer.ClaimTenant)
                .RequireAssertion(c => Enum.TryParse<TenantRole>(c.User.FindFirst(JwtTokenIssuer.ClaimTenantRole)?.Value, out var r)
                                       && TenantPermissions.CanManageDataConnections(r)))
            .AddPolicy(PlatformOwner, p =>
            {
                p.RequireAuthenticatedUser().RequireClaim(JwtTokenIssuer.ClaimPlatformRole, nameof(PlatformRole.PlatformOwner));
                if (requireAdminMfa)
                {
                    p.RequireClaim(JwtTokenIssuer.ClaimAuthMethods, "mfa");
                }
            });
        return services;
    }

    /// <summary>Requires the tenant's licence to grant <paramref name="feature"/>; otherwise 403 FEATURE_NOT_ENTITLED.</summary>
    public static TBuilder RequireFeature<TBuilder>(this TBuilder builder, string feature)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (invocation, next) =>
        {
            var http = invocation.HttpContext;
            var ctx = http.RequestServices.GetRequiredService<IRequestContext>();
            if (ctx.TenantId is not { } tenantId)
            {
                return Errors.Result(http, 401, "AUTH_REQUIRED", "Authentication is required.");
            }

            var entitlements = await http.RequestServices.GetRequiredService<IEntitlementService>().GetAsync(tenantId, http.RequestAborted);
            return entitlements.Has(feature)
                ? await next(invocation)
                : Errors.Result(http, 403, "FEATURE_NOT_ENTITLED", $"Your licence does not include '{feature}'.");
        });
}
