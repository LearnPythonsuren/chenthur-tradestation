using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.Persistence;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Keeps the shared instrument master and the provider symbol mappings current (spec §5.3, §6.3). A session that
/// can list instruments calls <see cref="SyncAsync"/> after it connects; for each vendor list the connection is
/// entitled to, the list is downloaded only when it is older than the refresh interval, and a lease row makes sure
/// one session in the deployment does the download. Mappings that vanish from a list are closed, not deleted.
/// </summary>
public sealed class InstrumentMasterSynchronizer(
    IServiceScopeFactory scopes,
    IOptions<MarketDataOptions> options,
    TimeProvider clock,
    ILogger<InstrumentMasterSynchronizer> logger)
{
    public sealed record SyncOutcome(string ListCode, bool Downloaded, int Total, int Added, int Retired, int Skipped, string? Error);

    /// <summary>Lists the connection may use: entitled segments, narrowed to the ones the client selected.</summary>
    public async Task<IReadOnlyList<string>> ListCodesAsync(Guid connectionId, IInstrumentSource source, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var connection = await db.ProviderConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == connectionId)
            .Select(c => new { c.SelectedSegments })
            .SingleOrDefaultAsync(ct);
        if (connection is null)
        {
            return [];
        }

        var segments = await db.ProviderEntitlements.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.ProviderConnectionId == connectionId && e.Status == EntitlementStatus.Active
                        && e.ValidFrom <= now && (e.ValidTo == null || e.ValidTo > now))
            .Select(e => new { e.ExchangeCode, e.SegmentCode })
            .Distinct()
            .ToListAsync(ct);
        return segments
            .Where(s => connection.SelectedSegments.Count == 0
                        || (connection.SelectedSegments.TryGetValue(s.ExchangeCode, out var chosen) && chosen.Contains(s.SegmentCode)))
            .Select(s => source.ListCodeFor(s.ExchangeCode, s.SegmentCode))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<SyncOutcome>> SyncAsync(Guid connectionId, string providerCode, IInstrumentSource source, string owner, CancellationToken ct)
    {
        var results = new List<SyncOutcome>();
        var providerId = await ProviderIdAsync(providerCode, ct);
        if (providerId is null)
        {
            return results;
        }

        foreach (var listCode in await ListCodesAsync(connectionId, source, ct))
        {
            ct.ThrowIfCancellationRequested();
            var syncId = await TryClaimAsync(providerId.Value, providerCode, listCode, owner, ct);
            if (syncId is null)
            {
                results.Add(new SyncOutcome(listCode, false, 0, 0, 0, 0, null));
                continue;
            }

            try
            {
                var instruments = await source.GetInstrumentsAsync(listCode, ct);
                var outcome = await ApplyAsync(providerId.Value, providerCode, listCode, instruments, ct);
                await FinishAsync(syncId.Value, s => s.Complete(outcome.Version, outcome.Total, outcome.Added, outcome.Retired, outcome.Skipped, clock.GetUtcNow()), CancellationToken.None);
                logger.LogInformation(
                    "Instrument list {Provider}/{List} updated: {Total} instruments, {Added} added, {Retired} retired, {Skipped} skipped",
                    providerCode, listCode, outcome.Total, outcome.Added, outcome.Retired, outcome.Skipped);
                results.Add(new SyncOutcome(listCode, true, outcome.Total, outcome.Added, outcome.Retired, outcome.Skipped, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                var (code, message) = ex is ProviderException pe ? (pe.Code, pe.Message) : (ProviderErrorCodes.ProviderError, "The instrument list could not be loaded.");
                if (ex is not ProviderException)
                {
                    logger.LogWarning("Instrument list {Provider}/{List} failed with {ExceptionType}", providerCode, listCode, ex.GetType().Name);
                }

                await FinishAsync(syncId.Value, s => s.Fail(code, message, clock.GetUtcNow()), CancellationToken.None);
                results.Add(new SyncOutcome(listCode, true, 0, 0, 0, 0, message));
            }
            catch (OperationCanceledException)
            {
                // Session ended mid-download: hand the lease back so another session can retry.
                await FinishAsync(syncId.Value, s => s.Fail(ProviderErrorCodes.SessionLost, "The session ended during the download.", clock.GetUtcNow()), CancellationToken.None);
                throw;
            }
        }

        return results;
    }

    /// <summary>Writes one downloaded list. Public for tests; the worker calls it through <see cref="SyncAsync"/>.</summary>
    public async Task<(string Version, int Total, int Added, int Retired, int Skipped)> ApplyAsync(
        Guid providerId, string providerCode, string listCode, IReadOnlyList<ProviderInstrument> instruments, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var version = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var exchanges = await EnsureExchangesAsync(instruments.Select(i => i.ExchangeCode), ct);

        var rows = new List<ProviderInstrument>(instruments.Count);
        var seenSymbols = new HashSet<string>(StringComparer.Ordinal);
        var seenCanonical = new HashSet<(Guid, string, string)>();
        var skipped = 0;
        foreach (var i in instruments)
        {
            if (!exchanges.TryGetValue(i.ExchangeCode.ToUpperInvariant(), out var exchangeId)
                || string.IsNullOrWhiteSpace(i.ProviderSymbol)
                || string.IsNullOrWhiteSpace(i.CanonicalSymbol)
                || i.CanonicalSymbol.Length > Instrument.MaxSymbolLength
                || i.ProviderSymbol.Length > 150
                || !seenSymbols.Add(i.ProviderSymbol)
                || !seenCanonical.Add((exchangeId, i.SegmentCode.ToUpperInvariant(), i.CanonicalSymbol.ToUpperInvariant())))
            {
                skipped++;
                continue;
            }

            rows.Add(i);
        }

        var added = 0;
        var batch = Math.Max(100, options.Value.InstrumentSyncBatchSize);
        for (var start = 0; start < rows.Count; start += batch)
        {
            ct.ThrowIfCancellationRequested();
            added += await ApplyBatchAsync(providerId, providerCode, listCode, version, exchanges, rows.Skip(start).Take(batch).ToList(), now, ct);
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var retired = await db.ProviderInstrumentMappings
            .Where(m => m.ProviderId == providerId && m.ProviderExchange == listCode && m.ValidTo == null && m.MasterVersion != version)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.ValidTo, now).SetProperty(m => m.UpdatedAt, now), ct);
        if (retired > 0)
        {
            var exchangeIds = exchanges.Values.ToList();
            await db.Instruments
                .Where(i => i.Active && exchangeIds.Contains(i.ExchangeId)
                            && !db.ProviderInstrumentMappings.Any(m => m.InstrumentId == i.Id && m.ValidTo == null))
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Active, false).SetProperty(i => i.UpdatedAt, now), ct);
        }

        return (version, rows.Count, added, retired, skipped);
    }

    private async Task<int> ApplyBatchAsync(
        Guid providerId, string providerCode, string listCode, string version, IReadOnlyDictionary<string, Guid> exchanges,
        IReadOnlyList<ProviderInstrument> rows, DateTimeOffset now, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var symbols = rows.Select(r => r.ProviderSymbol).ToList();
        var mappings = await db.ProviderInstrumentMappings
            .Where(m => m.ProviderId == providerId && m.ProviderExchange == listCode && m.ValidTo == null && symbols.Contains(m.ProviderSymbol))
            .ToDictionaryAsync(m => m.ProviderSymbol, StringComparer.Ordinal, ct);
        var exchangeIds = rows.Select(r => exchanges[r.ExchangeCode.ToUpperInvariant()]).Distinct().ToList();
        var canonical = rows.Select(r => r.CanonicalSymbol.ToUpperInvariant()).Distinct().ToList();
        var instruments = (await db.Instruments
                .Where(i => exchangeIds.Contains(i.ExchangeId) && canonical.Contains(i.CanonicalSymbol))
                .ToListAsync(ct))
            .ToDictionary(i => (i.ExchangeId, i.SegmentCode, i.CanonicalSymbol));

        var added = 0;
        foreach (var row in rows)
        {
            var exchangeId = exchanges[row.ExchangeCode.ToUpperInvariant()];
            var key = (exchangeId, row.SegmentCode.ToUpperInvariant(), row.CanonicalSymbol.ToUpperInvariant());
            if (!instruments.TryGetValue(key, out var instrument))
            {
                instrument = new Instrument(Guid.NewGuid(), exchangeId, row.ExchangeCode, row.SegmentCode, row.CanonicalSymbol, now);
                db.Instruments.Add(instrument);
                instruments[key] = instrument;
                added++;
            }

            instrument.Update(row.Details, now);
            if (mappings.TryGetValue(row.ProviderSymbol, out var mapping) && mapping.InstrumentId == instrument.Id)
            {
                mapping.Refresh(row.ProviderToken, row.ProviderShortSymbol, version, now);
                continue;
            }

            if (mapping is not null)
            {
                // The vendor reused an identifier for a different instrument: close the old mapping and save that
                // first, so the partial unique index never sees two current rows for the identifier.
                mapping.Close(now);
                await db.SaveChangesAsync(ct);
            }

            db.ProviderInstrumentMappings.Add(new ProviderInstrumentMapping(
                Guid.NewGuid(), providerId, providerCode, exchangeId, instrument.Id, listCode, row.ProviderSymbol,
                row.ProviderToken, row.ProviderShortSymbol, version, now));
        }

        await db.SaveChangesAsync(ct);
        return added;
    }

    private async Task<Dictionary<string, Guid>> EnsureExchangesAsync(IEnumerable<string> codes, CancellationToken ct)
    {
        var wanted = codes.Select(c => c.ToUpperInvariant()).Distinct().ToList();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var existing = await db.Exchanges.Where(e => wanted.Contains(e.Code)).ToDictionaryAsync(e => e.Code, e => e.Id, StringComparer.Ordinal, ct);
        foreach (var code in wanted.Where(c => !existing.ContainsKey(c)))
        {
            if (ExchangeCatalogue.Find(code) is not { } d)
            {
                logger.LogWarning("Provider listed instruments on unknown exchange {Exchange}; they are skipped", code);
                continue;
            }

            var exchange = new Exchange(Guid.NewGuid(), d.Code, d.Name, d.CountryCode, d.Timezone, d.IsSynthetic, clock.GetUtcNow());
            db.Exchanges.Add(exchange);
            try
            {
                await db.SaveChangesAsync(ct);
                existing[exchange.Code] = exchange.Id;
            }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
            {
                db.Entry(exchange).State = EntityState.Detached;
                existing[d.Code] = await db.Exchanges.Where(e => e.Code == d.Code).Select(e => e.Id).SingleAsync(ct);
            }
        }

        return existing;
    }

    private async Task<Guid?> ProviderIdAsync(string providerCode, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.Providers.Where(p => p.Code == providerCode).Select(p => (Guid?)p.Id).SingleOrDefaultAsync(ct);
    }

    /// <returns>The sync row id when this caller won the lease and the list is due; otherwise null.</returns>
    private async Task<Guid?> TryClaimAsync(Guid providerId, string providerCode, string listCode, string owner, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var row = await db.InstrumentMasterSyncs.AsNoTracking().SingleOrDefaultAsync(s => s.ProviderId == providerId && s.ProviderExchange == listCode, ct);
        if (row is null)
        {
            var created = new InstrumentMasterSync(Guid.NewGuid(), providerId, providerCode, listCode);
            db.InstrumentMasterSyncs.Add(created);
            try
            {
                await db.SaveChangesAsync(ct);
                row = created;
            }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
            {
                return null;
            }
        }

        var freshUntil = row.LastSucceededAt + TimeSpan.FromHours(Math.Max(1, options.Value.InstrumentRefreshHours));
        if (freshUntil > now)
        {
            return null;
        }

        var lease = now + TimeSpan.FromMinutes(Math.Max(1, options.Value.InstrumentSyncLeaseMinutes));
        var claimed = await db.InstrumentMasterSyncs
            .Where(s => s.Id == row.Id && (s.LeaseExpiresAt == null || s.LeaseExpiresAt < now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LeaseOwner, owner)
                .SetProperty(x => x.LeaseExpiresAt, lease)
                .SetProperty(x => x.Status, InstrumentSyncStatus.Running)
                .SetProperty(x => x.StartedAt, now), ct);
        return claimed == 1 ? row.Id : null;
    }

    private async Task FinishAsync(Guid syncId, Action<InstrumentMasterSync> finish, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.InstrumentMasterSyncs.SingleAsync(s => s.Id == syncId, ct);
        finish(row);
        await db.SaveChangesAsync(ct);
    }
}
