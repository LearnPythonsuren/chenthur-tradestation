using TradeStation.Api.Hosting;
using TradeStation.Application.Common;
using TradeStation.Application.MarketData;

namespace TradeStation.Api.Endpoints;

/// <summary>
/// Spec §7.4 (Phase 3 part): exchanges, instrument search and lookup, last quote. Each call is limited to what the
/// caller's own data connections are entitled to; live streaming goes through the realtime hub.
/// </summary>
internal static class MarketEndpoints
{
    public static void MapMarketEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup(string.Empty).WithTags("Market data").RequireAuthorization(Policies.TenantMember);

        g.MapGet("/exchanges", (InstrumentService svc, CancellationToken ct) => svc.ListExchangesAsync(ct));
        g.MapGet("/instruments/search", (string? q, string? exchange, string? segment, string? type, int? limit, InstrumentService svc, CancellationToken ct) =>
            svc.SearchAsync(q, exchange, segment, type, limit, ct));
        g.MapGet("/instruments/{id:guid}", (Guid id, InstrumentService svc, CancellationToken ct) => svc.GetAsync(id, ct));

        // Watchlists keep instrument ids; this resolves them in one call. Unknown or hidden ids are left out.
        g.MapGet("/instruments", (string? ids, InstrumentService svc, CancellationToken ct) => svc.LookupAsync(ParseIds(ids), ct));
        g.MapGet("/market/quote/{instrumentId:guid}", (Guid instrumentId, InstrumentService svc, CancellationToken ct) =>
            svc.GetQuoteAsync(instrumentId, ct));
    }

    private static List<Guid> ParseIds(string? ids)
    {
        var parts = (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > InstrumentService.MaxLookup)
        {
            throw AppException.Validation("TOO_MANY_IDS", $"Ask for at most {InstrumentService.MaxLookup} instruments at once.");
        }

        var result = new List<Guid>(parts.Length);
        foreach (var p in parts)
        {
            result.Add(Guid.TryParse(p, out var id) ? id : throw AppException.Validation("INSTRUMENT_ID_INVALID", "Instrument ids must be UUIDs separated by commas."));
        }

        return result;
    }
}
