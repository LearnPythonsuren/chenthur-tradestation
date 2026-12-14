using Microsoft.EntityFrameworkCore;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Licensing;
using TradeStation.Domain.Licensing;
using TradeStation.Domain.MarketData;

namespace TradeStation.Application.MarketData;

/// <summary>Why an instrument cannot be served to a tenant. Codes are stable and safe to show.</summary>
public static class MarketAccessCodes
{
    public const string LicenceRequired = "LICENCE_REQUIRED";
    public const string InstrumentNotFound = "INSTRUMENT_NOT_FOUND";
    public const string NoActiveConnection = "NO_ACTIVE_CONNECTION";
    public const string NotOfferedByProvider = "NOT_OFFERED_BY_PROVIDER";
    public const string NotEntitled = "NOT_ENTITLED";
    public const string QuotaExceeded = "SUBSCRIPTION_LIMIT";
}

/// <summary>A tenant data connection and the exchange segments it may deliver quotes for.</summary>
public sealed record AccessibleConnection(
    Guid Id,
    Guid ProviderId,
    string ProviderCode,
    bool WantedConnected,
    ProviderConnectionStatus Status,
    DateTimeOffset CreatedAt,
    IReadOnlySet<string> QuoteSegments)
{
    public static string Key(string exchangeCode, string segmentCode) => $"{exchangeCode.ToUpperInvariant()}|{segmentCode.ToUpperInvariant()}";

    public bool Covers(string exchangeCode, string segmentCode) => QuoteSegments.Contains(Key(exchangeCode, segmentCode));
}

/// <summary>Outcome for one instrument: the connection that serves it, or why none can.</summary>
public sealed record AccessDecision(Guid InstrumentId, AccessibleConnection? Connection, string? Code, string? Message)
{
    public bool Allowed => Connection is not null;
}

/// <summary>
/// Decides which of a tenant's data connections may serve an instrument (spec §4.3 step 8, §7.4: "all endpoints
/// must enforce tenant/provider entitlement checks"). Three things must all hold: the software licence includes
/// market watch, the connection holds a current provider entitlement for the instrument's exchange segment (and the
/// client selected that segment), and the provider lists the instrument. Queries take the tenant explicitly and
/// bypass the request-bound filters, so the realtime gateway and the API share one implementation.
/// </summary>
public sealed class MarketAccessService(IAppDbContext db, IEntitlementService licences, TimeProvider clock)
{
    private static readonly MarketDataType[] QuoteTypes = [MarketDataType.Quote, MarketDataType.LastTradedPrice];

    public async Task<bool> HasMarketWatchAsync(Guid tenantId, CancellationToken ct) =>
        (await licences.GetAsync(tenantId, ct)).Has(FeatureKeys.MarketWatch);

    /// <summary>The tenant's connections that hold at least one quote entitlement.</summary>
    public async Task<IReadOnlyList<AccessibleConnection>> GetConnectionsAsync(Guid tenantId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var connections = await db.ProviderConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.TenantId == tenantId)
            .Select(c => new { c.Id, c.ProviderId, c.ProviderCode, c.DesiredState, c.Status, c.CreatedAt, c.SelectedSegments })
            .ToListAsync(ct);
        if (connections.Count == 0)
        {
            return [];
        }

        var ids = connections.Select(c => c.Id).ToList();
        var grants = await db.ProviderEntitlements.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.TenantId == tenantId && ids.Contains(e.ProviderConnectionId)
                        && e.Status == EntitlementStatus.Active && QuoteTypes.Contains(e.DataType)
                        && e.ValidFrom <= now && (e.ValidTo == null || e.ValidTo > now))
            .Select(e => new { e.ProviderConnectionId, e.ExchangeCode, e.SegmentCode })
            .ToListAsync(ct);

        var result = new List<AccessibleConnection>();
        foreach (var c in connections)
        {
            var segments = grants
                .Where(g => g.ProviderConnectionId == c.Id)
                .Where(g => c.SelectedSegments.Count == 0
                            || (c.SelectedSegments.TryGetValue(g.ExchangeCode, out var chosen) && chosen.Contains(g.SegmentCode)))
                .Select(g => AccessibleConnection.Key(g.ExchangeCode, g.SegmentCode))
                .ToHashSet(StringComparer.Ordinal);
            if (segments.Count > 0)
            {
                result.Add(new AccessibleConnection(c.Id, c.ProviderId, c.ProviderCode, c.DesiredState == ConnectionDesiredState.Connected, c.Status, c.CreatedAt, segments));
            }
        }

        // Prefer a running session, then the oldest connection, so the choice is stable between calls.
        return result
            .OrderByDescending(c => c.WantedConnected)
            .ThenByDescending(c => c.Status == ProviderConnectionStatus.Connected)
            .ThenBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .ToList();
    }

    /// <summary>Picks a serving connection for each instrument. Only connections the client wants connected count.</summary>
    public async Task<IReadOnlyList<AccessDecision>> ResolveAsync(Guid tenantId, IReadOnlyCollection<Guid> instrumentIds, CancellationToken ct)
    {
        var ids = instrumentIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        if (!await HasMarketWatchAsync(tenantId, ct))
        {
            return ids.Select(id => new AccessDecision(id, null, MarketAccessCodes.LicenceRequired, "Your licence does not include market watch.")).ToList();
        }

        var connections = (await GetConnectionsAsync(tenantId, ct)).Where(c => c.WantedConnected).ToList();
        var instruments = await db.Instruments.AsNoTracking()
            .Where(i => ids.Contains(i.Id) && i.Active)
            .Select(i => new { i.Id, i.ExchangeCode, i.SegmentCode })
            .ToDictionaryAsync(i => i.Id, ct);
        var providerIds = connections.Select(c => c.ProviderId).Distinct().ToList();
        var offered = providerIds.Count == 0
            ? []
            : (await db.ProviderInstrumentMappings.AsNoTracking()
                .Where(m => ids.Contains(m.InstrumentId) && providerIds.Contains(m.ProviderId) && m.ValidTo == null)
                .Select(m => new { m.InstrumentId, m.ProviderId })
                .ToListAsync(ct))
                .Select(m => (m.InstrumentId, m.ProviderId))
                .ToHashSet();

        var decisions = new List<AccessDecision>(ids.Count);
        foreach (var id in ids)
        {
            if (!instruments.TryGetValue(id, out var instrument))
            {
                decisions.Add(new AccessDecision(id, null, MarketAccessCodes.InstrumentNotFound, "No such instrument."));
                continue;
            }

            if (connections.Count == 0)
            {
                decisions.Add(new AccessDecision(id, null, MarketAccessCodes.NoActiveConnection, "Connect a data connection to receive quotes."));
                continue;
            }

            var listing = connections.Where(c => offered.Contains((id, c.ProviderId))).ToList();
            var serving = listing.FirstOrDefault(c => c.Covers(instrument.ExchangeCode, instrument.SegmentCode));
            decisions.Add(serving is not null
                ? new AccessDecision(id, serving, null, null)
                : listing.Count == 0
                    ? new AccessDecision(id, null, MarketAccessCodes.NotOfferedByProvider, "None of your connected data providers lists this instrument.")
                    : new AccessDecision(id, null, MarketAccessCodes.NotEntitled, "Your data subscription does not cover this exchange segment."));
        }

        return decisions;
    }
}
