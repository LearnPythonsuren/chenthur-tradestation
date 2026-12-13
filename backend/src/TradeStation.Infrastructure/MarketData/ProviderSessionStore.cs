using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradeStation.Application.MarketData;
using TradeStation.Domain.Audit;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.Persistence;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// The market-data worker's view of provider connections. Every write is a single conditional UPDATE guarded by
/// the lease owner (and, where it matters, the desired state), so a worker never overrides a newer client
/// decision and two workers never run the same session. Reads span tenants on purpose: this is a system process.
/// </summary>
public sealed class ProviderSessionStore(IServiceScopeFactory scopes, TimeProvider clock)
{
    public sealed record Candidate(Guid Id, Guid TenantId, string ProviderCode);

    public sealed record SessionState(ConnectionDesiredState Desired, string? Owner);

    public sealed record SessionStats(long EventsReceived, DateTimeOffset? LastEventAt, RateLimitStatus? RateLimit);

    public async Task<IReadOnlyList<Candidate>> FindClaimableAsync(string owner, IReadOnlyCollection<Guid> running, int max, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        return await db.ProviderConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.DesiredState == ConnectionDesiredState.Connected
                        && (c.SessionOwner == null || c.LeaseExpiresAt < now || c.SessionOwner == owner)
                        && !running.Contains(c.Id))
            .OrderBy(c => c.UpdatedAt)
            .Take(max)
            .Select(c => new Candidate(c.Id, c.TenantId, c.ProviderCode))
            .ToListAsync(ct);
    }

    /// <summary>Atomically takes the session lease. Only one worker can win.</summary>
    public async Task<bool> TryClaimAsync(Guid id, string owner, TimeSpan lease, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var rows = await db.ProviderConnections.IgnoreQueryFilters()
            .Where(c => c.Id == id
                        && c.DesiredState == ConnectionDesiredState.Connected
                        && (c.SessionOwner == null || c.LeaseExpiresAt < now || c.SessionOwner == owner))
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.SessionOwner, owner)
                .SetProperty(c => c.LeaseExpiresAt, now + lease), ct);
        return rows == 1;
    }

    public async Task<IReadOnlyDictionary<Guid, SessionState>> GetStatesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.ProviderConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => new SessionState(c.DesiredState, c.SessionOwner), ct);
    }

    public async Task<ProviderConnection?> LoadAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.ProviderConnections.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
    }

    /// <returns>False when the session is no longer wanted or no longer ours.</returns>
    public async Task<bool> MarkConnectedAsync(Guid id, Guid tenantId, string owner, int failedAttempts, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var rows = await Owned(db, id, owner).Where(c => c.DesiredState == ConnectionDesiredState.Connected)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ProviderConnectionStatus.Connected)
                .SetProperty(c => c.LastConnectedAt, now)
                .SetProperty(c => c.LastHeartbeatAt, now)
                .SetProperty(c => c.EventsReceived, 0L)
                .SetProperty(c => c.LastEventAt, (DateTimeOffset?)null)
                .SetProperty(c => c.ReconnectAttempts, 0)
                .SetProperty(c => c.NextRetryAt, (DateTimeOffset?)null), ct);
        if (rows == 1)
        {
            await AuditAsync(db, tenantId, id, owner, AuditActions.ProviderSessionOpened, new Dictionary<string, string?>
            {
                ["afterFailedAttempts"] = failedAttempts.ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, ct);
        }

        return rows == 1;
    }

    /// <summary>Renews the lease and records session statistics.</summary>
    /// <returns>False when the row is gone or another worker holds the lease.</returns>
    public async Task<bool> HeartbeatAsync(Guid id, string owner, TimeSpan lease, SessionStats stats, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var rateLimit = stats.RateLimit is null ? null : JsonSerializer.Serialize(stats.RateLimit, MarketDataJson.Options);
        var rows = await Owned(db, id, owner)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.LeaseExpiresAt, now + lease)
                .SetProperty(c => c.LastHeartbeatAt, now)
                .SetProperty(c => c.EventsReceived, stats.EventsReceived)
                .SetProperty(c => c.LastEventAt, stats.LastEventAt)
                .SetProperty(c => c.RateLimitJson, rateLimit), ct);
        return rows == 1;
    }

    /// <returns>False when the session is no longer wanted or no longer ours.</returns>
    public async Task<bool> MarkReconnectingAsync(
        Guid id, Guid tenantId, string owner, string code, string message, int attempts, DateTimeOffset nextRetryAt, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var safe = ProviderConnection.Truncate(message);
        var rows = await Owned(db, id, owner).Where(c => c.DesiredState == ConnectionDesiredState.Connected)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ProviderConnectionStatus.Reconnecting)
                .SetProperty(c => c.LastErrorCode, code)
                .SetProperty(c => c.LastErrorMessage, safe)
                .SetProperty(c => c.LastErrorAt, now)
                .SetProperty(c => c.ReconnectAttempts, attempts)
                .SetProperty(c => c.NextRetryAt, nextRetryAt)
                .SetProperty(c => c.LastHeartbeatAt, now), ct);

        // Audit the drop, not every retry, so a long outage does not flood the trail.
        if (rows == 1 && attempts == 1)
        {
            await AuditAsync(db, tenantId, id, owner, AuditActions.ProviderSessionLost, new Dictionary<string, string?> { ["code"] = code }, ct);
        }

        return rows == 1;
    }

    /// <summary>A non-retryable failure: give up, release the lease and reset the desired state.</summary>
    public async Task MarkFailedAsync(Guid id, Guid tenantId, string owner, string code, string message, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var safe = ProviderConnection.Truncate(message);
        var rows = await Owned(db, id, owner)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ProviderConnectionStatus.Failed)
                .SetProperty(c => c.DesiredState, ConnectionDesiredState.Disconnected)
                .SetProperty(c => c.SessionOwner, (string?)null)
                .SetProperty(c => c.LeaseExpiresAt, (DateTimeOffset?)null)
                .SetProperty(c => c.LastErrorCode, code)
                .SetProperty(c => c.LastErrorMessage, safe)
                .SetProperty(c => c.LastErrorAt, now)
                .SetProperty(c => c.NextRetryAt, (DateTimeOffset?)null)
                .SetProperty(c => c.LastDisconnectedAt, now), ct);
        if (rows == 1)
        {
            await AuditAsync(db, tenantId, id, owner, AuditActions.ProviderSessionFailed, new Dictionary<string, string?> { ["code"] = code }, ct);
        }
    }

    /// <summary>
    /// The worker stopped its session. If the client asked to disconnect, record that it is closed; otherwise
    /// (worker shutting down or losing interest) hand the lease back so another worker picks the session up.
    /// </summary>
    public async Task EndSessionAsync(Guid id, Guid tenantId, string owner, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow();
        var closed = await Owned(db, id, owner).Where(c => c.DesiredState == ConnectionDesiredState.Disconnected)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ProviderConnectionStatus.Disconnected)
                .SetProperty(c => c.SessionOwner, (string?)null)
                .SetProperty(c => c.LeaseExpiresAt, (DateTimeOffset?)null)
                .SetProperty(c => c.NextRetryAt, (DateTimeOffset?)null)
                .SetProperty(c => c.LastDisconnectedAt, now), ct);
        if (closed == 1)
        {
            await AuditAsync(db, tenantId, id, owner, AuditActions.ProviderSessionClosed, null, ct);
            return;
        }

        await Owned(db, id, owner).Where(c => c.DesiredState == ConnectionDesiredState.Connected)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ProviderConnectionStatus.Connecting)
                .SetProperty(c => c.SessionOwner, (string?)null)
                .SetProperty(c => c.LeaseExpiresAt, (DateTimeOffset?)null), ct);
    }

    private static IQueryable<ProviderConnection> Owned(AppDbContext db, Guid id, string owner) =>
        db.ProviderConnections.IgnoreQueryFilters().Where(c => c.Id == id && c.SessionOwner == owner);

    // Written after the state change it describes; a crash in between loses only the audit row, never state.
    private async Task AuditAsync(AppDbContext db, Guid tenantId, Guid connectionId, string owner, string action, Dictionary<string, string?>? metadata, CancellationToken ct)
    {
        var correlation = "worker:" + owner;
        if (correlation.Length > 100)
        {
            correlation = correlation[..100];
        }

        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenantId, null, action, "provider_connection", connectionId.ToString(), correlation, null, metadata, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
    }
}
