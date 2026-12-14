namespace TradeStation.Realtime.Market;

/// <summary>
/// What each browser connection on this gateway watches. A subscription is fixed to the tenant (from the token)
/// and the data connection that was allowed to serve it, so a quote is only ever delivered within its tenant.
/// </summary>
public sealed class SubscriptionRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Client> _clients = new(StringComparer.Ordinal);

    /// <summary>(tenant, data connection, instrument) → number of browser connections watching it.</summary>
    private readonly Dictionary<FeedKey, int> _feeds = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int ClientCount
    {
        get
        {
            lock (_gate)
            {
                return _clients.Count;
            }
        }
    }

    public int FeedCount
    {
        get
        {
            lock (_gate)
            {
                return _feeds.Count;
            }
        }
    }

    /// <summary>Completes when the set of watched feeds changes.</summary>
    public Task Changed
    {
        get
        {
            lock (_gate)
            {
                return _changed.Task;
            }
        }
    }

    public static string Group(FeedKey key) => $"q:{key.TenantId:N}:{key.ConnectionId:N}:{key.InstrumentId:N}";

    public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId:N}";

    public void AddClient(string clientId, Guid tenantId)
    {
        lock (_gate)
        {
            _clients[clientId] = new Client(tenantId);
        }
    }

    public int CountFor(string clientId)
    {
        lock (_gate)
        {
            return _clients.TryGetValue(clientId, out var c) ? c.Instruments.Count : 0;
        }
    }

    /// <summary>The instruments the client already watches, out of <paramref name="instrumentIds"/>.</summary>
    public IReadOnlySet<Guid> Watching(string clientId, IEnumerable<Guid> instrumentIds)
    {
        lock (_gate)
        {
            return _clients.TryGetValue(clientId, out var c)
                ? instrumentIds.Where(c.Instruments.ContainsKey).ToHashSet()
                : new HashSet<Guid>();
        }
    }

    /// <summary>Records the subscription. Returns the feed it replaced (a different serving connection), if any.</summary>
    public FeedKey? Add(string clientId, Guid instrumentId, Guid connectionId)
    {
        lock (_gate)
        {
            if (!_clients.TryGetValue(clientId, out var client))
            {
                throw new InvalidOperationException("Unknown client.");
            }

            FeedKey? replaced = null;
            if (client.Instruments.TryGetValue(instrumentId, out var previous))
            {
                if (previous == connectionId)
                {
                    return null;
                }

                replaced = new FeedKey(client.TenantId, previous, instrumentId);
                Release(replaced.Value);
            }

            client.Instruments[instrumentId] = connectionId;
            var key = new FeedKey(client.TenantId, connectionId, instrumentId);
            _feeds[key] = _feeds.GetValueOrDefault(key) + 1;
            Signal();
            return replaced;
        }
    }

    /// <summary>Removes the subscription and returns its feed, or null if the client did not watch it.</summary>
    public FeedKey? Remove(string clientId, Guid instrumentId)
    {
        lock (_gate)
        {
            if (!_clients.TryGetValue(clientId, out var client) || !client.Instruments.Remove(instrumentId, out var connectionId))
            {
                return null;
            }

            var key = new FeedKey(client.TenantId, connectionId, instrumentId);
            Release(key);
            Signal();
            return key;
        }
    }

    public void RemoveClient(string clientId)
    {
        lock (_gate)
        {
            if (!_clients.Remove(clientId, out var client))
            {
                return;
            }

            foreach (var (instrumentId, connectionId) in client.Instruments)
            {
                Release(new FeedKey(client.TenantId, connectionId, instrumentId));
            }

            if (client.Instruments.Count > 0)
            {
                Signal();
            }
        }
    }

    public bool IsWatched(FeedKey key)
    {
        lock (_gate)
        {
            return _feeds.ContainsKey(key);
        }
    }

    /// <summary>Instruments wanted from each data connection, for the market-data workers.</summary>
    public Dictionary<Guid, IReadOnlyCollection<Guid>> Interest()
    {
        lock (_gate)
        {
            return _feeds.Keys
                .GroupBy(k => k.ConnectionId)
                .ToDictionary(g => g.Key, g => (IReadOnlyCollection<Guid>)g.Select(k => k.InstrumentId).Distinct().ToList());
        }
    }

    private void Release(FeedKey key)
    {
        var count = _feeds.GetValueOrDefault(key) - 1;
        if (count > 0)
        {
            _feeds[key] = count;
        }
        else
        {
            _feeds.Remove(key);
        }
    }

    private void Signal()
    {
        var previous = _changed;
        _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }

    private sealed class Client(Guid tenantId)
    {
        public Guid TenantId { get; } = tenantId;

        /// <summary>Instrument → the data connection serving it.</summary>
        public Dictionary<Guid, Guid> Instruments { get; } = [];
    }
}

/// <summary>One instrument's quotes from one tenant data connection.</summary>
public readonly record struct FeedKey(Guid TenantId, Guid ConnectionId, Guid InstrumentId);
