using System.Diagnostics.Metrics;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Market-data pipeline metrics (spec §11.2). The meter name matches the "TradeStation.*" pattern that
/// ServiceDefaults exports over OpenTelemetry. Tags never carry tenant ids, symbols or credentials.
/// </summary>
public static class MarketDataMetrics
{
    public const string MeterName = "TradeStation.MarketData";

    private static readonly Meter Meter = new(MeterName, "1.0");

    public static readonly Counter<long> MessagesReceived = Meter.CreateCounter<long>(
        "tradestation.md.messages.received", description: "Normalised events read from provider sessions.");

    public static readonly Counter<long> EventsPublished = Meter.CreateCounter<long>(
        "tradestation.md.events.published", description: "Quotes published to realtime gateways.");

    public static readonly Counter<long> EventsDropped = Meter.CreateCounter<long>(
        "tradestation.md.events.dropped", description: "Events not published, tagged with the reason.");

    public static readonly Counter<long> ParseFailures = Meter.CreateCounter<long>(
        "tradestation.md.parse.failures", description: "Provider messages that could not be read.");

    public static readonly Counter<long> SequenceGaps = Meter.CreateCounter<long>(
        "tradestation.md.sequence.gaps", description: "Messages missing according to provider sequence numbers.");

    public static readonly Histogram<double> ProcessingLatency = Meter.CreateHistogram<double>(
        "tradestation.md.processing.latency", "ms", "Time from receiving a provider message to publishing it.");

    public static readonly Counter<long> SubscriptionChanges = Meter.CreateCounter<long>(
        "tradestation.md.subscription.changes", description: "Instruments subscribed or unsubscribed at providers.");

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<object, Func<(int Sessions, int Subscriptions, int Stale)>> Sources = new();

    static MarketDataMetrics()
    {
        Meter.CreateObservableGauge("tradestation.md.sessions", () => Sources.Values.Sum(f => f().Sessions), description: "Provider sessions this worker runs.");
        Meter.CreateObservableGauge("tradestation.md.subscriptions", () => Sources.Values.Sum(f => f().Subscriptions), description: "Instruments subscribed across this worker's sessions.");
        Meter.CreateObservableGauge("tradestation.md.instruments.stale", () => Sources.Values.Sum(f => f().Stale), description: "Subscribed instruments with no recent update.");
    }

    /// <summary>Adds a supervisor's session counts to the gauges until it is removed.</summary>
    public static void Observe(object source, Func<(int Sessions, int Subscriptions, int Stale)> read) => Sources[source] = read;

    public static void StopObserving(object source) => Sources.TryRemove(source, out _);
}
