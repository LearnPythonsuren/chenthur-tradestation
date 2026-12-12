using Microsoft.Extensions.Options;
using TradeStation.Application.Common;

namespace TradeStation.Api.Endpoints;

internal sealed record SystemInfo(
    string Product,
    string Vendor,
    string Version,
    string DeploymentMode,
    string DefaultTimezone,
    bool DemoMode,
    bool LiveTradingAvailable,
    bool PaperTradingAvailable);

internal static class SystemEndpoints
{
    public static void MapSystemEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/system/info", (IOptions<TenancyOptions> tenancy, IConfiguration config) => new SystemInfo(
                "Chenthur TradeStation",
                "Chenthur Info Tech",
                typeof(SystemEndpoints).Assembly.GetName().Version?.ToString(3) ?? "0.1.0",
                tenancy.Value.DeploymentMode.ToString(),
                tenancy.Value.DefaultTimezone,
                config.GetValue("Product:DemoMode", false),
                // Live execution is not implemented and is disabled by default (spec §0 rule 7).
                LiveTradingAvailable: false,
                // Paper trading arrives in Phase 5.
                PaperTradingAvailable: false))
            .AllowAnonymous()
            .WithTags("System");
    }
}
