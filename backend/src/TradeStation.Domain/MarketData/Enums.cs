namespace TradeStation.Domain.MarketData;

public enum ProviderType
{
    MarketData = 0,
}

/// <summary>Whether an adapter exists for a catalogued provider.</summary>
public enum ProviderAvailability
{
    Available = 0,

    /// <summary>Listed so clients can see it is planned, but no adapter exists. It needs the vendor's official
    /// documentation, test credentials and confirmation that the client's agreement permits the use (spec §5.4).</summary>
    DocumentationRequired = 1,

    /// <summary>
    /// Usable, but built from the vendor's public documentation and not yet verified against the live API. Clients
    /// see a warning and must test with their own credentials (spec §0 rule 8).
    /// </summary>
    Unverified = 2,
}

public static class ProviderAvailabilityExtensions
{
    /// <summary>Clients can create and connect connections for the provider.</summary>
    public static bool IsUsable(this ProviderAvailability availability) =>
        availability is ProviderAvailability.Available or ProviderAvailability.Unverified;
}

public enum ProviderEnvironment
{
    Sandbox = 0,
    Live = 1,
}

/// <summary>What the client asked for. The market-data worker converges the session towards it.</summary>
public enum ConnectionDesiredState
{
    Disconnected = 0,
    Connected = 1,
}

/// <summary>Observed state of a provider connection.</summary>
public enum ProviderConnectionStatus
{
    /// <summary>Saved (or credentials replaced) and not tested since.</summary>
    Untested = 0,

    /// <summary>The last test with the current credentials succeeded; no session is open.</summary>
    Verified = 1,

    /// <summary>The last test with the current credentials failed.</summary>
    TestFailed = 2,

    /// <summary>Connect requested; waiting for a market-data worker to open the session.</summary>
    Connecting = 3,

    Connected = 4,

    /// <summary>The session dropped; the worker is retrying with backoff.</summary>
    Reconnecting = 5,

    /// <summary>Disconnect requested; the worker is closing the session.</summary>
    Disconnecting = 6,

    Disconnected = 7,

    /// <summary>The provider refused the session with an error that retrying will not fix (for example rejected credentials).</summary>
    Failed = 8,
}

/// <summary>Market-data capabilities, modelled independently (spec §2.3). Treat names as a public contract.</summary>
public enum MarketDataType
{
    InstrumentMaster = 0,
    Quote = 1,
    LastTradedPrice = 2,
    Ohlc = 3,
    Tick = 4,
    Depth = 5,
    TimeAndSales = 6,
    VolumeTurnover = 7,
    Futures = 8,
    OptionChain = 9,
    Greeks = 10,
    ImpliedVolatility = 11,
    OpenInterest = 12,
    CorporateActions = 13,
    News = 14,
    ExchangeStatus = 15,
}

public enum EntitlementStatus
{
    Active = 0,
    Inactive = 1,
}

public enum EntitlementSource
{
    /// <summary>Reported by the provider for this account during a connection test.</summary>
    ProviderReported = 0,

    /// <summary>Entered by the client or operator and not confirmed by the provider.</summary>
    Declared = 1,
}
