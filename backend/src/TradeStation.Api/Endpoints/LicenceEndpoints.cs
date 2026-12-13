using TradeStation.Api.Hosting;
using TradeStation.Application.Licensing;
using TradeStation.Contracts.Licensing;

namespace TradeStation.Api.Endpoints;

internal static class LicenceEndpoints
{
    public static void MapLicenceEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/licences").WithTags("Licensing");
        var member = g.MapGroup(string.Empty).RequireAuthorization(Policies.TenantMember);

        member.MapGet("/", (LicenceService svc, CancellationToken ct) => svc.ListAsync(ct));
        member.MapGet("/current", (LicenceService svc, CancellationToken ct) => svc.GetCurrentAsync(ct));
        member.MapGet("/features", (LicenceService svc, CancellationToken ct) => svc.GetEntitlementsAsync(ct));
        member.MapGet("/devices", (LicenceService svc, CancellationToken ct) => svc.ListDevicesAsync(ct));

        member.MapPost("/activate", (ActivateDeviceRequest body, LicenceService svc, CancellationToken ct) => svc.ActivateDeviceAsync(body, ct))
            .RequireAuthorization(Policies.LicenceDeviceManager);
        member.MapPost("/deactivate-device", async (DeactivateDeviceRequest body, LicenceService svc, CancellationToken ct) =>
            {
                await svc.DeactivateDeviceAsync(body.ActivationId, ct);
                return Results.NoContent();
            })
            .RequireAuthorization(Policies.LicenceDeviceManager);

        // Machine-to-machine: local installations renew their signed licence token here.
        g.MapPost("/heartbeat", (LicenceHeartbeatRequest body, LicenceService svc, CancellationToken ct) => svc.HeartbeatAsync(body, ct))
            .AllowAnonymous().RequireRateLimiting(RateLimits.LicencePublic);

        // Public verification keys (JWKS) for offline licence-token validation.
        g.MapGet("/signing-keys", (LicenceService svc) => svc.GetPublicKeys()).AllowAnonymous();
    }
}
