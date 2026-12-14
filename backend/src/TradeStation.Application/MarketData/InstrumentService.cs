using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Contracts.MarketData;
using TradeStation.Domain.MarketData;

namespace TradeStation.Application.MarketData;

/// <summary>
/// Instrument and quote reads for the API (spec §7.4). The instrument master is shared reference data, but a tenant
/// only sees instruments that one of its own data connections lists and is entitled to, so the platform never
/// reveals what another client's subscription covers.
/// </summary>
public sealed class InstrumentService(
    IAppDbContext db,
    IRequestContext ctx,
    MarketAccessService access,
    IMarketBus bus)
{
    public const int MaxSearchResults = 50;
    public const int MaxLookup = 200;

    private static readonly Dictionary<string, string> SegmentNames = new(StringComparer.Ordinal)
    {
        [SegmentCodes.Cash] = "Cash",
        [SegmentCodes.FuturesAndOptions] = "Futures and options",
        [SegmentCodes.CurrencyDerivatives] = "Currency derivatives",
        [SegmentCodes.Index] = "Indices",
        [SegmentCodes.Commodity] = "Commodities",
    };

    public async Task<IReadOnlyList<ExchangeDto>> ListExchangesAsync(CancellationToken ct)
    {
        var scope = await ScopeAsync(ct);
        var segmentsByExchange = scope.Segments
            .Select(k => k.Split('|'))
            .GroupBy(p => p[0], p => p[1], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        if (segmentsByExchange.Count == 0)
        {
            return [];
        }

        var codes = segmentsByExchange.Keys.ToList();
        var exchanges = await db.Exchanges.AsNoTracking().Where(e => codes.Contains(e.Code)).OrderBy(e => e.Code).ToListAsync(ct);
        return exchanges
            .Select(e => new ExchangeDto(
                e.Code, e.Name, e.CountryCode, e.Timezone, e.IsSynthetic,
                segmentsByExchange[e.Code].Select(s => new ExchangeSegmentDto(s, SegmentNames.GetValueOrDefault(s, s))).ToList()))
            .ToList();
    }

    public async Task<InstrumentSearchResponse> SearchAsync(string? query, string? exchange, string? segment, string? type, int? limit, CancellationToken ct)
    {
        var term = (query ?? string.Empty).Trim();
        if (term.Length is < 1 or > 50)
        {
            throw AppException.Validation("SEARCH_QUERY_INVALID", "Enter 1 to 50 characters to search.");
        }

        InstrumentType? typeFilter = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            typeFilter = Enum.TryParse<InstrumentType>(type, ignoreCase: true, out var t) && Enum.IsDefined(t)
                ? t
                : throw AppException.Validation("INSTRUMENT_TYPE_INVALID", "Type must be Equity, Index, Future, Option or Other.");
        }

        var take = Math.Clamp(limit ?? 20, 1, MaxSearchResults);
        var scope = await ScopeAsync(ct);
        if (scope.Segments.Count == 0)
        {
            return new InstrumentSearchResponse([], false);
        }

        var segments = scope.Segments.ToList();
        var providers = scope.ProviderIds;
        var lower = term.ToLowerInvariant();
        var upper = term.ToUpperInvariant();
        var pattern = "%" + EscapeLike(lower) + "%";

        var q = db.Instruments.AsNoTracking()
            .Where(i => i.Active && segments.Contains(i.ExchangeCode + "|" + i.SegmentCode))
            .Where(i => db.ProviderInstrumentMappings.Any(m => m.InstrumentId == i.Id && m.ValidTo == null && providers.Contains(m.ProviderId)))
            .Where(i => EF.Functions.Like(i.SearchText, pattern, "\\"));
        if (!string.IsNullOrWhiteSpace(exchange))
        {
            var e = exchange.Trim().ToUpperInvariant();
            q = q.Where(i => i.ExchangeCode == e);
        }

        if (!string.IsNullOrWhiteSpace(segment))
        {
            var s = segment.Trim().ToUpperInvariant();
            q = q.Where(i => i.SegmentCode == s);
        }

        if (typeFilter is { } tf)
        {
            q = q.Where(i => i.InstrumentType == tf);
        }

        // Exact symbol first, then symbols that start with the term, then the shortest symbols.
        var rows = await q
            .OrderByDescending(i => i.CanonicalSymbol == upper)
            .ThenByDescending(i => i.CanonicalSymbol.StartsWith(upper))
            .ThenBy(i => i.CanonicalSymbol.Length)
            .ThenBy(i => i.CanonicalSymbol)
            .ThenBy(i => i.ExchangeCode)
            .Take(take + 1)
            .ToListAsync(ct);
        var synthetic = await SyntheticExchangesAsync(ct);
        return new InstrumentSearchResponse(rows.Take(take).Select(i => ToDto(i, synthetic)).ToList(), rows.Count > take);
    }

    public async Task<InstrumentDto> GetAsync(Guid id, CancellationToken ct)
    {
        var found = await LookupAsync([id], ct);
        return found.Count == 1 ? found[0] : throw NotFound();
    }

    /// <summary>Instruments by id, limited to what the caller may see. Unknown or hidden ids are left out.</summary>
    public async Task<IReadOnlyList<InstrumentDto>> LookupAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count > MaxLookup)
        {
            throw AppException.Validation("TOO_MANY_IDS", $"Ask for at most {MaxLookup} instruments at once.");
        }

        var distinct = ids.Distinct().ToList();
        var scope = await ScopeAsync(ct);
        if (distinct.Count == 0 || scope.Segments.Count == 0)
        {
            return [];
        }

        var segments = scope.Segments.ToList();
        var providers = scope.ProviderIds;
        var rows = await db.Instruments.AsNoTracking()
            .Where(i => distinct.Contains(i.Id) && segments.Contains(i.ExchangeCode + "|" + i.SegmentCode))
            .Where(i => db.ProviderInstrumentMappings.Any(m => m.InstrumentId == i.Id && providers.Contains(m.ProviderId)))
            .ToListAsync(ct);
        var synthetic = await SyntheticExchangesAsync(ct);
        var byId = rows.ToDictionary(r => r.Id);
        return distinct.Where(byId.ContainsKey).Select(id => ToDto(byId[id], synthetic)).ToList();
    }

    /// <summary>Last quote the platform received for the instrument through the tenant's serving connection.</summary>
    public async Task<MarketQuoteDto> GetQuoteAsync(Guid instrumentId, CancellationToken ct)
    {
        var tenantId = ctx.RequireTenantId();
        var decision = (await access.ResolveAsync(tenantId, [instrumentId], ct)).Single();
        if (decision.Connection is not { } connection)
        {
            throw decision.Code == MarketAccessCodes.InstrumentNotFound
                ? NotFound()
                : AppException.Conflict(decision.Code ?? MarketAccessCodes.NotEntitled, decision.Message ?? "This instrument cannot be served.");
        }

        var quotes = await bus.GetLastQuotesAsync(connection.Id, [instrumentId], ct);
        return quotes.Count == 1
            ? quotes[0]
            : throw AppException.NotFound("NO_QUOTE_YET", "No quote has been received for this instrument yet. Add it to a watchlist to subscribe.");
    }

    public static InstrumentDto ToDto(Instrument i, IReadOnlySet<string> syntheticExchanges) => new(
        i.Id,
        i.ExchangeCode,
        i.SegmentCode,
        i.CanonicalSymbol,
        i.DisplayName,
        i.AssetClass.ToString(),
        i.InstrumentType.ToString(),
        i.QuoteCurrency,
        i.ExpiryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Format(i.StrikePrice),
        i.OptionType?.ToString(),
        Format(i.LotSize),
        Format(i.TickSize),
        i.Isin,
        i.Underlying,
        i.Active,
        syntheticExchanges.Contains(i.ExchangeCode));

    public static string? Format(decimal? value) => value?.ToString("0.########", CultureInfo.InvariantCulture);

    private async Task<(IReadOnlySet<string> Segments, List<Guid> ProviderIds)> ScopeAsync(CancellationToken ct)
    {
        var tenantId = ctx.RequireTenantId();
        if (!await access.HasMarketWatchAsync(tenantId, ct))
        {
            throw AppException.Forbidden(MarketAccessCodes.LicenceRequired, "Your licence does not include market watch.");
        }

        var connections = await access.GetConnectionsAsync(tenantId, ct);
        return (connections.SelectMany(c => c.QuoteSegments).ToHashSet(StringComparer.Ordinal),
            connections.Select(c => c.ProviderId).Distinct().ToList());
    }

    private async Task<IReadOnlySet<string>> SyntheticExchangesAsync(CancellationToken ct) =>
        (await db.Exchanges.AsNoTracking().Where(e => e.IsSynthetic).Select(e => e.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private static AppException NotFound() => AppException.NotFound(MarketAccessCodes.InstrumentNotFound, "No such instrument.");
}
