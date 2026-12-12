using TradeStation.Api.Hosting;
using TradeStation.Application.Tenancy;
using TradeStation.Contracts.Tenancy;
using TradeStation.Domain.Licensing;

namespace TradeStation.Api.Endpoints;

internal static class TenantEndpoints
{
    public static void MapTenantEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/tenant").WithTags("Tenant").RequireAuthorization(Policies.TenantMember);

        g.MapGet("/", (TenantService svc, CancellationToken ct) => svc.GetCurrentAsync(ct));
        g.MapPatch("/", (UpdateTenantRequest body, TenantService svc, CancellationToken ct) => svc.UpdateAsync(body, ct))
            .RequireAuthorization(Policies.TenantOwner);
        g.MapGet("/members", (TenantService svc, CancellationToken ct) => svc.ListMembersAsync(ct));
        g.MapGet("/audit-events", (int? page, int? pageSize, TenantService svc, CancellationToken ct) => svc.ListAuditEventsAsync(page, pageSize, ct))
            .RequireAuthorization(Policies.TenantOwner)
            .RequireFeature(FeatureKeys.AuditView);
    }
}
