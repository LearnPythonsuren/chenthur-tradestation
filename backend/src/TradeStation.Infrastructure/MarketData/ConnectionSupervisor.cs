using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Runs in the market-data worker. Every few seconds it converges provider sessions on what clients asked for:
/// it claims wanted connections with a database lease (so each session runs in exactly one worker), opens one
/// session per connection (spec §4.4), renews leases and reports health, reconnects with exponential backoff and
/// jitter, gives up on errors that retrying cannot fix, and closes sessions that are no longer wanted.
/// </summary>
public sealed class ConnectionSupervisor(
    ProviderSessionStore store,
    IProviderRegistry registry,
    ProviderCredentialVault vault,
    IOptions<MarketDataOptions> options,
    TimeProvider clock,
    ILogger<ConnectionSupervisor> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, SessionRunner> _runners = new();

    /// <summary>Identifies this worker in leases. Unique per process start.</summary>
    public string InstanceId { get; init; } = $"{Environment.MachineName}:{Environment.ProcessId}:{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}";

    public int RunningSessions => _runners.Count;

    /// <summary>Whether this worker currently runs a session for the connection.</summary>
    public bool IsRunning(Guid connectionId) => _runners.ContainsKey(connectionId);

    private TimeSpan Lease => TimeSpan.FromSeconds(Math.Max(5, options.Value.LeaseSeconds));

    /// <summary>One reconcile pass. Public so tests can drive the supervisor deterministically.</summary>
    public async Task ReconcileAsync(CancellationToken ct)
    {
        var running = _runners.Keys.ToList();
        if (running.Count > 0)
        {
            var states = await store.GetStatesAsync(running, ct);
            foreach (var id in running)
            {
                var runner = _runners[id];
                var wanted = states.TryGetValue(id, out var state)
                             && state.Desired == Domain.MarketData.ConnectionDesiredState.Connected
                             && state.Owner == InstanceId;
                if (!wanted || runner.Completed)
                {
                    _runners.TryRemove(id, out _);
                    await runner.StopAsync();
                    if (states.ContainsKey(id))
                    {
                        await store.EndSessionAsync(id, runner.TenantId, InstanceId, ct);
                    }

                    continue;
                }

                if (!await store.HeartbeatAsync(id, InstanceId, Lease, runner.Stats, ct))
                {
                    // Lease lost (for example after a long pause): another worker may own it now. Stop quietly.
                    _runners.TryRemove(id, out _);
                    await runner.StopAsync();
                }
            }
        }

        var capacity = Math.Max(0, options.Value.MaxSessionsPerWorker - _runners.Count);
        if (capacity == 0)
        {
            return;
        }

        foreach (var candidate in await store.FindClaimableAsync(InstanceId, [.. _runners.Keys], capacity, ct))
        {
            if (!await store.TryClaimAsync(candidate.Id, InstanceId, Lease, ct))
            {
                continue;
            }

            var adapter = registry.GetAdapter(candidate.ProviderCode);
            if (adapter is null)
            {
                await store.MarkFailedAsync(candidate.Id, candidate.TenantId, InstanceId, ProviderErrorCodes.Unavailable,
                    "This data provider is not available in this installation.", ct);
                continue;
            }

            var runner = new SessionRunner(candidate, adapter, store, vault, options.Value, clock, logger, InstanceId);
            _runners[candidate.Id] = runner;
            runner.Start();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        foreach (var (id, runner) in _runners.ToArray())
        {
            _runners.TryRemove(id, out _);
            await runner.StopAsync();
            try
            {
                await store.EndSessionAsync(id, runner.TenantId, InstanceId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not hand back the session lease for {ConnectionId}; it expires on its own", id);
            }
        }

        logger.LogInformation("Market-data supervisor {Instance} stopped", InstanceId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Market-data supervisor {Instance} started", InstanceId);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Max(1, options.Value.ReconcileIntervalSeconds)), clock);
        try
        {
            do
            {
                try
                {
                    await ReconcileAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Reconcile pass failed; retrying at the next interval");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>Owns one provider session: connect, read, and reconnect with backoff until stopped.</summary>
    private sealed class SessionRunner(
        ProviderSessionStore.Candidate candidate,
        IMarketDataProvider adapter,
        ProviderSessionStore store,
        ProviderCredentialVault vault,
        MarketDataOptions options,
        TimeProvider clock,
        ILogger logger,
        string owner) : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Random _random = new();
        private Task _task = Task.CompletedTask;
        private long _events;
        private long _lastEventTicks;
        private volatile IMarketDataSession? _session;

        public Guid TenantId => candidate.TenantId;

        public bool Completed => _task.IsCompleted;

        public ProviderSessionStore.SessionStats Stats
        {
            get
            {
                var ticks = Interlocked.Read(ref _lastEventTicks);
                return new(Interlocked.Read(ref _events), ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero), _session?.RateLimit);
            }
        }

        public void Start() => _task = Task.Run(() => RunAsync(_cts.Token));

        public async Task StopAsync()
        {
            await _cts.CancelAsync();
            try
            {
                await _task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
            {
                // Cancelled or slow to close; the lease protects against a duplicate session.
            }

            Dispose();
        }

        public void Dispose() => _cts.Dispose();

        private async Task RunAsync(CancellationToken ct)
        {
            var attempt = 0;
            while (!ct.IsCancellationRequested)
            {
                string code;
                string message;
                bool retryable;
                IMarketDataSession? session = null;
                try
                {
                    var row = await store.LoadAsync(candidate.Id, ct);
                    if (row is null)
                    {
                        return;
                    }

                    var connectSeconds = Math.Max(1, options.ConnectTimeoutSeconds);
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(connectSeconds), clock))
                    using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token))
                    {
                        try
                        {
                            session = await adapter.ConnectAsync(vault.BuildConfig(row), linked.Token);
                        }
                        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !ct.IsCancellationRequested)
                        {
                            throw new ProviderException(ProviderErrorCodes.Timeout, $"The provider did not open the session within {connectSeconds} seconds.", isRetryable: true);
                        }
                    }

                    _session = session;
                    Interlocked.Exchange(ref _events, 0);
                    Interlocked.Exchange(ref _lastEventTicks, 0);
                    if (!await store.MarkConnectedAsync(candidate.Id, candidate.TenantId, owner, attempt, ct))
                    {
                        return;
                    }

                    attempt = 0;

                    // Phase 3 adds instrument subscriptions; they are re-sent here after every reconnect.
                    await session.SubscribeAsync([], ct);
                    await foreach (var e in session.ReadEventsAsync(ct))
                    {
                        Interlocked.Increment(ref _events);
                        Interlocked.Exchange(ref _lastEventTicks, e.ReceivedAtUtc.UtcTicks);
                    }

                    (code, message, retryable) = (ProviderErrorCodes.SessionLost, "The provider closed the session.", true);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (ProviderException ex)
                {
                    (code, message, retryable) = (ex.Code, ex.Message, ex.IsRetryable);
                }
                catch (CryptographicException)
                {
                    (code, message, retryable) = (ProviderConnectionService.CredentialsUnreadable, "The stored credentials cannot be decrypted with the configured keys.", false);
                }
                catch (Exception ex)
                {
                    // Vendor exception messages can contain URLs or tokens: log only the type.
                    logger.LogWarning("Session {ConnectionId} failed with {ExceptionType}", candidate.Id, ex.GetType().Name);
                    (code, message, retryable) = (ProviderErrorCodes.ProviderError, "The provider session failed unexpectedly.", true);
                }
                finally
                {
                    _session = null;
                    if (session is not null)
                    {
                        await CloseQuietlyAsync(session);
                    }
                }

                if (!retryable)
                {
                    await store.MarkFailedAsync(candidate.Id, candidate.TenantId, owner, code, message, CancellationToken.None);
                    return;
                }

                attempt++;
                var delay = ReconnectPolicy.Delay(
                    attempt,
                    TimeSpan.FromSeconds(Math.Max(1, options.ReconnectBaseDelaySeconds)),
                    TimeSpan.FromSeconds(Math.Max(1, options.ReconnectMaxDelaySeconds)),
                    _random);
                try
                {
                    if (!await store.MarkReconnectingAsync(candidate.Id, candidate.TenantId, owner, code, message, attempt, clock.GetUtcNow() + delay, ct))
                    {
                        return;
                    }

                    await Task.Delay(delay, clock, ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task CloseQuietlyAsync(IMarketDataSession session)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await session.DisconnectAsync(timeout.Token);
            }
            catch (Exception ex)
            {
                logger.LogDebug("Closing session {ConnectionId} raised {ExceptionType}", candidate.Id, ex.GetType().Name);
            }

            await session.DisposeAsync();
        }
    }
}
