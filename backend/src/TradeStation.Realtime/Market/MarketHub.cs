using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;

namespace TradeStation.Realtime.Market;

/// <summary>
/// Live quotes for the signed-in workspace (spec §7.8). The tenant always comes from the validated token, never
/// from the client. Each Subscribe call is checked like the REST API: licence, an entitled data connection that
/// lists the instrument, and a per-connection quota. Quotes then arrive as "quote" messages and feed health as
/// "feedStatus" messages. A client resubscribes after reconnecting: subscriptions do not outlive the connection.
/// </summary>
[Authorize(Policy = RealtimePolicies.TenantMember)]
public sealed class MarketHub(
    MarketAccessService access,
    IMarketBus bus,
    SubscriptionRegistry registry,
    IOptions<RealtimeOptions> options,
    TimeProvider clock,
    ILogger<MarketHub> logger) : Hub
{
    public const string QuoteMethod = "quote";
    public const string FeedStatusMethod = "feedStatus";

    private static readonly Meter Meter = new("TradeStation.Realtime");
    private static readonly Counter<long> Rejections = Meter.CreateCounter<long>(
        "tradestation.realtime.subscription.rejections", description: "Instruments a client asked for and was refused, by reason.");

    public override async Task OnConnectedAsync()
    {
        if (TenantId() is not { } tenantId)
        {
            Context.Abort();
            return;
        }

        registry.AddClient(Context.ConnectionId, tenantId);
        await Groups.AddToGroupAsync(Context.ConnectionId, SubscriptionRegistry.TenantGroup(tenantId));
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        // SignalR removes the connection from its groups itself.
        registry.RemoveClient(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task<SubscribeResultDto> Subscribe(Guid[] instrumentIds)
    {
        var tenantId = TenantId() ?? throw new HubException("Not signed in to a workspace.");
        var limits = options.Value;
        var ids = (instrumentIds ?? []).Distinct().ToList();
        if (ids.Count == 0 || ids.Count > limits.MaxInstrumentsPerCall)
        {
            throw new HubException($"Subscribe to between 1 and {limits.MaxInstrumentsPerCall} instruments per call.");
        }

        var ct = Context.ConnectionAborted;
        var already = registry.Watching(Context.ConnectionId, ids);
        var room = Math.Max(0, limits.MaxSubscriptionsPerClient - registry.CountFor(Context.ConnectionId));
        var rejected = new List<SubscriptionRejectionDto>();
        var wanted = new List<Guid>();
        foreach (var id in ids)
        {
            if (already.Contains(id) || wanted.Count < room)
            {
                wanted.Add(id);
            }
            else
            {
                rejected.Add(new SubscriptionRejectionDto(id, MarketAccessCodes.QuotaExceeded, $"You can watch at most {limits.MaxSubscriptionsPerClient} instruments at once."));
            }
        }

        var accepted = new List<Guid>();
        var byConnection = new Dictionary<Guid, List<Guid>>();
        foreach (var decision in wanted.Count == 0 ? [] : await access.ResolveAsync(tenantId, wanted, ct))
        {
            if (decision.Connection is not { } connection)
            {
                rejected.Add(new SubscriptionRejectionDto(decision.InstrumentId, decision.Code ?? MarketAccessCodes.NotEntitled, decision.Message ?? "This instrument cannot be served."));
                continue;
            }

            var key = new FeedKey(tenantId, connection.Id, decision.InstrumentId);
            if (registry.Add(Context.ConnectionId, decision.InstrumentId, connection.Id) is { } replaced)
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, SubscriptionRegistry.Group(replaced), ct);
            }

            await Groups.AddToGroupAsync(Context.ConnectionId, SubscriptionRegistry.Group(key), ct);
            accepted.Add(decision.InstrumentId);
            (byConnection.TryGetValue(connection.Id, out var list) ? list : byConnection[connection.Id] = []).Add(decision.InstrumentId);
        }

        foreach (var r in rejected)
        {
            Rejections.Add(1, new KeyValuePair<string, object?>("reason", r.Code));
        }

        // Last known quotes so the screen fills at once; each carries its receive time, so an old one shows as old.
        var snapshots = new List<MarketQuoteDto>();
        foreach (var (connectionId, instruments) in byConnection)
        {
            try
            {
                snapshots.AddRange(await bus.GetLastQuotesAsync(connectionId, instruments, ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Last quotes unavailable ({ExceptionType}); live quotes will follow", ex.GetType().Name);
            }
        }

        return new SubscribeResultDto(accepted, snapshots, rejected, registry.CountFor(Context.ConnectionId), limits.MaxSubscriptionsPerClient);
    }

    public async Task<int> Unsubscribe(Guid[] instrumentIds)
    {
        var ids = (instrumentIds ?? []).Distinct().ToList();
        if (ids.Count > options.Value.MaxInstrumentsPerCall)
        {
            throw new HubException($"Unsubscribe from at most {options.Value.MaxInstrumentsPerCall} instruments per call.");
        }

        foreach (var id in ids)
        {
            if (registry.Remove(Context.ConnectionId, id) is { } key)
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, SubscriptionRegistry.Group(key), Context.ConnectionAborted);
            }
        }

        return registry.CountFor(Context.ConnectionId);
    }

    /// <summary>Heartbeat: lets clients measure round-trip time and confirm they are still authorised.</summary>
    public PingResult Ping() => new(clock.GetUtcNow(), registry.CountFor(Context.ConnectionId), options.Value.MaxSubscriptionsPerClient);

    private Guid? TenantId() =>
        Guid.TryParse(Context.User?.FindFirst(RealtimePolicies.TenantClaim)?.Value, out var id) ? id : null;
}

public sealed record PingResult(DateTimeOffset ServerTimeUtc, int Subscriptions, int Limit);

public static class RealtimePolicies
{
    public const string TenantMember = "tenant-member";
    public const string TenantClaim = "tid";
}
