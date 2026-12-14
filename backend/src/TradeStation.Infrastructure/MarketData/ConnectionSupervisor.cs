using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Runs in the market-data worker. Every few seconds it converges provider sessions on what clients asked for:
/// it claims wanted connections with a database lease (so each session runs in exactly one worker), opens one
/// session per connection (spec §4.4), renews leases and reports health, reconnects with exponential backoff and
/// jitter, gives up on errors that retrying cannot fix, and closes sessions that are no longer wanted. Each open
/// session gets a <see cref="SessionPipeline"/> that subscribes what realtime clients want and publishes quotes.
/// </summary>
public sealed class ConnectionSupervisor(
    ProviderSessionStore store,
    IProviderRegistry registry,
    ProviderCredentialVault vault,
    IMarketBus bus,
    InstrumentMasterSynchronizer instruments,
    IServiceScopeFactory scopes,
    IOptions<MarketDataOptions> options,
    TimeProvider clock,
    ILogger<ConnectionSupervisor> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<Guid, SessionRunner> _runners = new();
    private readonly SemaphoreSlim _setup = new(1, 1);
    private IAsyncDisposable? _interestSubscription;

    /// <summary>Identifies this worker in leases. Unique per process start.</summary>
    public string InstanceId { get; init; } = $"{Environment.MachineName}:{Environment.ProcessId}:{Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant()}";

    public int RunningSessions => _runners.Count;

    /// <summary>Whether this worker currently runs a session for the connection.</summary>
    public bool IsRunning(Guid connectionId) => _runners.ContainsKey(connectionId);

    /// <summary>The running session's pipeline, for tests and diagnostics.</summary>
    public SessionPipeline? PipelineFor(Guid connectionId) => _runners.TryGetValue(connectionId, out var r) ? r.Pipeline : null;

    private TimeSpan Lease => TimeSpan.FromSeconds(Math.Max(5, options.Value.LeaseSeconds));

    /// <summary>One reconcile pass. Public so tests can drive the supervisor deterministically.</summary>
    public async Task ReconcileAsync(CancellationToken ct)
    {
        await EnsureSetUpAsync(ct);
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

            var runner = new SessionRunner(candidate, adapter, store, vault, bus, instruments, scopes, options.Value, clock, logger, InstanceId);
            _runners[candidate.Id] = runner;
            runner.Start();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        MarketDataMetrics.StopObserving(this);
        if (_interestSubscription is { } subscription)
        {
            _interestSubscription = null;
            await subscription.DisposeAsync();
        }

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

    /// <summary>Once per supervisor: wake sessions when clients change what they watch, and register metrics.</summary>
    private async Task EnsureSetUpAsync(CancellationToken ct)
    {
        if (_interestSubscription is not null)
        {
            return;
        }

        await _setup.WaitAsync(ct);
        try
        {
            if (_interestSubscription is null)
            {
                MarketDataMetrics.Observe(this, () => (
                    _runners.Count,
                    _runners.Values.Sum(r => r.Pipeline?.Subscriptions ?? 0),
                    _runners.Values.Sum(r => r.Pipeline?.StaleInstruments ?? 0)));
                _interestSubscription = await bus.SubscribeInterestChangesAsync(id =>
                {
                    if (_runners.TryGetValue(id, out var runner))
                    {
                        runner.Pipeline?.Wake();
                    }

                    return ValueTask.CompletedTask;
                }, ct);
            }
        }
        finally
        {
            _setup.Release();
        }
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
        IMarketBus bus,
        InstrumentMasterSynchronizer instruments,
        IServiceScopeFactory scopes,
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

        public SessionPipeline? Pipeline { get; private set; }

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
            var wasRunning = !_task.IsCompleted;
            await _cts.CancelAsync();
            try
            {
                await _task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
            {
                // Cancelled or slow to close; the lease protects against a duplicate session.
            }

            if (wasRunning)
            {
                await PublishStateAsync("Disconnected", null);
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

                    // A new session starts with nothing subscribed: the pipeline subscribes what clients want now.
                    using var pipeline = new SessionPipeline(
                        candidate.Id, candidate.TenantId, row.ProviderId, candidate.ProviderCode, session, adapter.Descriptor,
                        bus, scopes, options, clock, logger);
                    Pipeline = pipeline;
                    using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var background = Task.WhenAll(
                        pipeline.RunAsync(sessionCts.Token),
                        session is IInstrumentSource source ? SyncInstrumentsAsync(source, pipeline, sessionCts.Token) : Task.CompletedTask);
                    try
                    {
                        await foreach (var e in session.ReadEventsAsync(ct))
                        {
                            Interlocked.Increment(ref _events);
                            Interlocked.Exchange(ref _lastEventTicks, e.ReceivedAtUtc.UtcTicks);
                            await pipeline.HandleAsync(e, ct);
                        }
                    }
                    finally
                    {
                        await sessionCts.CancelAsync();
                        await AwaitQuietlyAsync(background);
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
                    await PublishStateAsync("Failed", message);
                    return;
                }

                await PublishStateAsync("Reconnecting", message);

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

        /// <summary>Downloads instrument lists that are due, then re-checks every hour while the session lives.</summary>
        private async Task SyncInstrumentsAsync(IInstrumentSource source, SessionPipeline pipeline, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var results = await instruments.SyncAsync(candidate.Id, candidate.ProviderCode, source, owner, ct);
                    if (results.Any(r => r.Downloaded))
                    {
                        pipeline.Wake();
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    logger.LogWarning("Instrument sync for {ConnectionId} failed with {ExceptionType}", candidate.Id, ex.GetType().Name);
                }

                try
                {
                    await Task.Delay(TimeSpan.FromHours(1), clock, ct);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private async Task AwaitQuietlyAsync(Task task)
        {
            try
            {
                await task;
            }
            catch (OperationCanceledException)
            {
                // Expected when the session ends.
            }
            catch (Exception ex)
            {
                logger.LogDebug("Session {ConnectionId} background work ended with {ExceptionType}", candidate.Id, ex.GetType().Name);
            }
        }

        private async Task PublishStateAsync(string state, string? notice)
        {
            try
            {
                var pipeline = Pipeline;
                var status = new FeedStatusDto(
                    candidate.Id, candidate.ProviderCode, state, Stats.LastEventAt, 0, 0, 0, pipeline?.SequenceGapCount ?? 0, notice, clock.GetUtcNow());
                await bus.PublishFeedStatusAsync(candidate.TenantId, status, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogDebug("Feed status for {ConnectionId} not published ({ExceptionType})", candidate.Id, ex.GetType().Name);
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
