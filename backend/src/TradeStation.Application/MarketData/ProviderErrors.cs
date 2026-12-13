namespace TradeStation.Application.MarketData;

/// <summary>Stable error codes adapters report. Shown to clients; never rename, only add.</summary>
public static class ProviderErrorCodes
{
    public const string AuthFailed = "PROVIDER_AUTH_FAILED";
    public const string NotEntitled = "PROVIDER_NOT_ENTITLED";
    public const string RateLimited = "PROVIDER_RATE_LIMITED";
    public const string Timeout = "PROVIDER_TIMEOUT";
    public const string NetworkError = "PROVIDER_NETWORK_ERROR";
    public const string InvalidConfiguration = "PROVIDER_INVALID_CONFIGURATION";
    public const string SessionLost = "PROVIDER_SESSION_LOST";
    public const string SessionLimit = "PROVIDER_SESSION_LIMIT";
    public const string SubscriptionLimit = "PROVIDER_SUBSCRIPTION_LIMIT";
    public const string Unavailable = "PROVIDER_UNAVAILABLE";
    public const string ProviderError = "PROVIDER_ERROR";
}

/// <summary>
/// An expected provider failure. <see cref="Exception.Message"/> must be safe to show and to log: never
/// include credentials, tokens, signed URLs or raw vendor payloads.
/// </summary>
public sealed class ProviderException(string code, string message, bool isRetryable) : Exception(message)
{
    public string Code { get; } = code;

    /// <summary>False for errors that retrying will not fix (rejected credentials, missing entitlement, bad configuration).</summary>
    public bool IsRetryable { get; } = isRetryable;
}
