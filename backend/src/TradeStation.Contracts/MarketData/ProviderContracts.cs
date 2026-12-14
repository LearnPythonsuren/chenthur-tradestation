namespace TradeStation.Contracts.MarketData;

// Secret values are write-only: they appear in requests and never in any response (spec §7.3).

/// <param name="Kind">"text" (returned to the client) or "secret" (write-only).</param>
public sealed record ProviderFieldDto(string Key, string Label, string Kind, bool Required, int? MinLength, int MaxLength, string? Help);

/// <param name="Availability">"Available", "Unverified" (usable, built from public documentation and not yet verified against
/// the live API) or "DocumentationRequired" (listed, but no adapter yet).</param>
/// <param name="Synthetic">True for simulators that never deliver real market data.</param>
public sealed record ProviderDto(
    string Code,
    string DisplayName,
    string Type,
    string Description,
    string Availability,
    string? AvailabilityNote,
    bool Enabled,
    bool Synthetic,
    string? DocumentationUrl,
    IReadOnlyList<string> Environments,
    IReadOnlyList<ProviderFieldDto> Fields,
    bool TestRequiresDisconnect = false);

public sealed record SegmentCapabilityDto(string Code, string Name, IReadOnlyList<string> DataTypes);

public sealed record ExchangeCapabilityDto(string Code, string Name, IReadOnlyList<SegmentCapabilityDto> Segments);

/// <summary>Null values mean the vendor does not publish that limit.</summary>
public sealed record ProviderLimitsDto(int? MaxSessionsPerConnection, int? MaxSubscriptions, int? MaxSubscriptionsPerRequest, int? RequestsPerSecond);

public sealed record ProviderCapabilitiesDto(
    string ProviderCode,
    bool Synthetic,
    IReadOnlyList<string> DataTypes,
    IReadOnlyList<ExchangeCapabilityDto> Exchanges,
    ProviderLimitsDto Limits,
    bool SupportsMultiplexedSession,
    bool ProvidesExchangeTimestamps,
    bool ProvidesSequenceNumbers);

/// <param name="Environment">"Sandbox" or "Live", as the provider supports.</param>
/// <param name="Settings">Non-secret fields, by key.</param>
/// <param name="Secrets">Secret fields, by key. Encrypted at rest and never returned.</param>
public sealed record CreateProviderConnectionRequest(
    string ProviderCode,
    string DisplayName,
    string Environment,
    IReadOnlyDictionary<string, string>? Settings,
    IReadOnlyDictionary<string, string>? Secrets);

/// <param name="SelectedSegments">Exchange code to segment codes to use. An empty object clears the choice (use all entitled).</param>
public sealed record UpdateProviderConnectionRequest(string? DisplayName, IReadOnlyDictionary<string, IReadOnlyList<string>>? SelectedSegments);

/// <summary>Replaces every secret field (and the non-secret settings). The connection must be disconnected.</summary>
public sealed record ReplaceProviderCredentialsRequest(IReadOnlyDictionary<string, string>? Settings, IReadOnlyDictionary<string, string>? Secrets);

public sealed record ConnectionTestSummaryDto(DateTimeOffset TestedAt, bool Succeeded, string? ErrorCode, string? Message, int? LatencyMs);

public sealed record ConnectionErrorDto(string Code, string? Message, DateTimeOffset At);

public sealed record RateLimitDto(string Scope, int? Limit, int? Remaining, DateTimeOffset? ResetsAt);

/// <param name="CredentialHints">Masked hints by secret field key (for example "…a1b2"); never the values.</param>
public sealed record ProviderConnectionDto(
    Guid Id,
    string ProviderCode,
    string ProviderName,
    bool Synthetic,
    string DisplayName,
    string Environment,
    string Status,
    string DesiredState,
    IReadOnlyDictionary<string, string> Settings,
    IReadOnlyDictionary<string, string> CredentialHints,
    DateTimeOffset CredentialsUpdatedAt,
    IReadOnlyDictionary<string, IReadOnlyList<string>> SelectedSegments,
    ConnectionTestSummaryDto? LastTest,
    DateTimeOffset? LastConnectedAt,
    DateTimeOffset? LastDisconnectedAt,
    ConnectionErrorDto? LastError,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ConnectionTestResponse(
    bool Succeeded,
    string? ErrorCode,
    string? Message,
    int LatencyMs,
    int EntitlementCount,
    RateLimitDto? RateLimit,
    ProviderConnectionDto Connection);

/// <param name="WaitingForWorker">Connect was requested but no market-data worker has picked the session up yet.</param>
/// <param name="Stale">The session should be live but no worker has reported for longer than the stale threshold.</param>
/// <param name="EventsReceived">Messages received in the current session.</param>
public sealed record ProviderConnectionHealthDto(
    Guid ConnectionId,
    string Status,
    string DesiredState,
    bool WaitingForWorker,
    bool Stale,
    int StaleAfterSeconds,
    DateTimeOffset? LastHeartbeatAt,
    int? HeartbeatAgeSeconds,
    DateTimeOffset? LastConnectedAt,
    DateTimeOffset? LastDisconnectedAt,
    long EventsReceived,
    DateTimeOffset? LastEventAt,
    int ReconnectAttempts,
    DateTimeOffset? NextRetryAt,
    ConnectionErrorDto? LastError,
    RateLimitDto? RateLimit,
    ConnectionTestSummaryDto? LastTest,
    ProviderCapabilitiesDto? AccountCapabilities,
    DateTimeOffset CheckedAt);

/// <param name="Effective">Active and inside its validity window now.</param>
public sealed record ProviderEntitlementDto(
    Guid Id,
    string ExchangeCode,
    string SegmentCode,
    string DataType,
    string Status,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo,
    string Source,
    DateTimeOffset? VerifiedAt,
    bool Effective);
