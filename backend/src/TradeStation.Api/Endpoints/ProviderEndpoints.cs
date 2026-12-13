using TradeStation.Api.Hosting;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;

namespace TradeStation.Api.Endpoints;

/// <summary>Spec §7.3. Every member of the workspace may read; managing needs the data-connection permission.</summary>
internal static class ProviderEndpoints
{
    public static void MapProviderEndpoints(this RouteGroupBuilder api)
    {
        var providers = api.MapGroup("/providers").WithTags("Data connections").RequireAuthorization(Policies.TenantMember);
        providers.MapGet("/", (ProviderConnectionService svc, CancellationToken ct) => svc.ListProvidersAsync(ct));
        providers.MapGet("/{code}/capabilities", (string code, ProviderConnectionService svc) => svc.GetCapabilities(code));

        var member = api.MapGroup("/provider-connections").WithTags("Data connections").RequireAuthorization(Policies.TenantMember);
        var manage = member.MapGroup(string.Empty).RequireAuthorization(Policies.DataConnectionManager);

        member.MapGet("/", (ProviderConnectionService svc, CancellationToken ct) => svc.ListAsync(ct));
        member.MapGet("/{id:guid}", (Guid id, ProviderConnectionService svc, CancellationToken ct) => svc.GetAsync(id, ct));
        member.MapGet("/{id:guid}/health", (Guid id, ProviderConnectionService svc, CancellationToken ct) => svc.GetHealthAsync(id, ct));
        member.MapGet("/{id:guid}/entitlements", (Guid id, ProviderConnectionService svc, CancellationToken ct) => svc.GetEntitlementsAsync(id, ct));

        manage.MapPost("/", async (CreateProviderConnectionRequest body, ProviderConnectionService svc, CancellationToken ct) =>
        {
            var created = await svc.CreateAsync(body, ct);
            return Results.Created($"/api/v1/provider-connections/{created.Id}", created);
        }).Produces<ProviderConnectionDto>(StatusCodes.Status201Created);
        manage.MapPatch("/{id:guid}", (Guid id, UpdateProviderConnectionRequest body, ProviderConnectionService svc, CancellationToken ct) => svc.UpdateAsync(id, body, ct));
        manage.MapPut("/{id:guid}/credentials", (Guid id, ReplaceProviderCredentialsRequest body, ProviderConnectionService svc, CancellationToken ct) =>
            svc.ReplaceCredentialsAsync(id, body, ct));

        // Calls the vendor: limited per workspace so a client cannot hammer a provider through us.
        manage.MapPost("/{id:guid}/test", (Guid id, ProviderConnectionService svc, CancellationToken ct) => svc.TestAsync(id, ct))
            .RequireRateLimiting(RateLimits.ProviderOperations);
        manage.MapPost("/{id:guid}/connect", async (Guid id, ProviderConnectionService svc, CancellationToken ct) =>
                Results.Accepted($"/api/v1/provider-connections/{id}/health", await svc.ConnectAsync(id, ct)))
            .Produces<ProviderConnectionDto>(StatusCodes.Status202Accepted)
            .RequireRateLimiting(RateLimits.ProviderOperations);
        manage.MapPost("/{id:guid}/disconnect", async (Guid id, ProviderConnectionService svc, CancellationToken ct) =>
            Results.Accepted($"/api/v1/provider-connections/{id}/health", await svc.DisconnectAsync(id, ct)))
            .Produces<ProviderConnectionDto>(StatusCodes.Status202Accepted);
        manage.MapDelete("/{id:guid}", async (Guid id, ProviderConnectionService svc, CancellationToken ct) =>
        {
            await svc.DeleteAsync(id, ct);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent);
    }
}
