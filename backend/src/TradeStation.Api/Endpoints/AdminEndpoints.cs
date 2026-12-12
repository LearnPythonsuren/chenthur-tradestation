using TradeStation.Api.Hosting;
using TradeStation.Application.Admin;
using TradeStation.Contracts.Admin;

namespace TradeStation.Api.Endpoints;

internal static class AdminEndpoints
{
    public static void MapAdminEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/admin").WithTags("Platform administration").RequireAuthorization(Policies.PlatformOwner);

        g.MapGet("/plans", (PlatformAdminService svc, CancellationToken ct) => svc.ListPlansAsync(ct));
        g.MapPost("/plans", async (UpsertPlanRequest body, PlatformAdminService svc, CancellationToken ct) =>
        {
            var plan = await svc.CreatePlanAsync(body, ct);
            return Results.Created($"/api/v1/admin/plans/{plan.Id}", plan);
        });
        g.MapPut("/plans/{id:guid}", (Guid id, UpsertPlanRequest body, PlatformAdminService svc, CancellationToken ct) => svc.UpdatePlanAsync(id, body, ct));

        g.MapGet("/tenants", (string? search, int? page, int? pageSize, PlatformAdminService svc, CancellationToken ct) =>
            svc.ListTenantsAsync(search, page, pageSize, ct));
        g.MapGet("/tenants/{id:guid}/licences", (Guid id, PlatformAdminService svc, CancellationToken ct) => svc.ListTenantLicencesAsync(id, ct));

        g.MapPost("/licences", async (IssueLicenceRequest body, PlatformAdminService svc, CancellationToken ct) =>
        {
            var issued = await svc.IssueLicenceAsync(body, ct);
            return Results.Created($"/api/v1/admin/licences/{issued.Licence.Id}", issued);
        });
        g.MapPost("/licences/{id:guid}/suspend", (Guid id, LicenceReasonRequest body, PlatformAdminService svc, CancellationToken ct) =>
            svc.SuspendLicenceAsync(id, body.Reason, ct));
        g.MapPost("/licences/{id:guid}/reinstate", (Guid id, PlatformAdminService svc, CancellationToken ct) => svc.ReinstateLicenceAsync(id, ct));
        g.MapPost("/licences/{id:guid}/revoke", (Guid id, LicenceReasonRequest body, PlatformAdminService svc, CancellationToken ct) =>
            svc.RevokeLicenceAsync(id, body.Reason, ct));
        g.MapPost("/licences/{id:guid}/extend", (Guid id, ExtendLicenceRequest body, PlatformAdminService svc, CancellationToken ct) =>
            svc.ExtendLicenceAsync(id, body, ct));

        g.MapGet("/audit-events", (Guid? tenantId, string? action, int? page, int? pageSize, PlatformAdminService svc, CancellationToken ct) =>
            svc.ListAuditEventsAsync(tenantId, action, page, pageSize, ct));
    }
}
