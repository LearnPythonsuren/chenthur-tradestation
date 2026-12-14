using System.Text.Json;
using System.Text.Json.Serialization;
using TradeStation.Domain.MarketData;

namespace TradeStation.Application.MarketData;

public enum ProviderFieldKind
{
    /// <summary>Stored in plain text and returned to the client (for example a client ID or region).</summary>
    Text = 0,

    /// <summary>Encrypted at rest and never returned to the client (API keys, secrets, passwords, tokens).</summary>
    Secret = 1,
}

/// <summary>One configuration field an adapter needs. Field keys are defined by the adapter, never guessed.</summary>
public sealed record ProviderField(
    string Key,
    string Label,
    ProviderFieldKind Kind,
    bool Required,
    int MaxLength,
    int? MinLength = null,
    string? Help = null);

public sealed record SegmentCapability(string Code, string Name, IReadOnlyList<MarketDataType> DataTypes);

public sealed record ExchangeCapability(string Code, string Name, IReadOnlyList<SegmentCapability> Segments);

/// <summary>Vendor limits the platform must respect. Null means "not published by the vendor".</summary>
public sealed record ProviderLimits(
    int? MaxSessionsPerConnection,
    int? MaxSubscriptions,
    int? MaxSubscriptionsPerRequest,
    int? RequestsPerSecond);

/// <summary>What a provider (or one account with it) can deliver.</summary>
public sealed record ProviderCapabilities(
    IReadOnlyList<MarketDataType> DataTypes,
    IReadOnlyList<ExchangeCapability> Exchanges,
    ProviderLimits Limits,
    bool SupportsMultiplexedSession,
    bool ProvidesExchangeTimestamps,
    bool ProvidesSequenceNumbers)
{
    public static readonly ProviderCapabilities None = new([], [], new ProviderLimits(null, null, null, null), false, false, false);

    public bool HasSegment(string exchangeCode, string segmentCode) =>
        Exchanges.Any(e => string.Equals(e.Code, exchangeCode, StringComparison.OrdinalIgnoreCase)
                           && e.Segments.Any(s => string.Equals(s.Code, segmentCode, StringComparison.OrdinalIgnoreCase)));
}

/// <summary>Static description of an adapter: identity, configuration fields and capabilities.</summary>
/// <param name="TestOpensSession">
/// The connection test opens a full vendor session. For a vendor that allows one session per key, testing while
/// the connection is connected would cut off the live session, so the platform refuses that test.
/// </param>
public sealed record ProviderDescriptor(
    string Code,
    string DisplayName,
    string Description,
    ProviderType Type,
    ProviderAvailability Availability,
    string? AvailabilityNote,
    bool IsSynthetic,
    string? DocumentationUrl,
    IReadOnlyList<ProviderEnvironment> Environments,
    IReadOnlyList<ProviderField> Fields,
    ProviderCapabilities Capabilities,
    bool TestOpensSession = false);

public sealed record RateLimitStatus(string Scope, int? Limit, int? Remaining, DateTimeOffset? ResetsAt);

/// <summary>One data permission reported by the provider for the tested account.</summary>
public sealed record EntitlementGrant(
    string ExchangeCode,
    string SegmentCode,
    MarketDataType DataType,
    DateTimeOffset? ValidFrom = null,
    DateTimeOffset? ValidTo = null);

/// <param name="Message">Safe for display: adapters must never put credentials or raw vendor payloads here.</param>
public sealed record ConnectionTestResult(
    bool Succeeded,
    string? ErrorCode,
    string? Message,
    ProviderCapabilities? AccountCapabilities,
    IReadOnlyList<EntitlementGrant> Entitlements,
    RateLimitStatus? RateLimit)
{
    public static ConnectionTestResult Failed(string code, string message, RateLimitStatus? rateLimit = null) =>
        new(false, code, message, null, [], rateLimit);
}

/// <summary>Everything an adapter needs to act for one connection. Secrets are decrypted only for the call.</summary>
public sealed record ProviderConnectionConfig(
    Guid ConnectionId,
    Guid TenantId,
    string ProviderCode,
    ProviderEnvironment Environment,
    IReadOnlyDictionary<string, string> Settings,
    ProviderSecrets Secrets);

/// <summary>
/// Decrypted secret fields. Redacted when converted to a string or serialised, so a log statement or an
/// exception message that captures it cannot leak the values.
/// </summary>
[JsonConverter(typeof(ProviderSecretsRedactingConverter))]
public sealed class ProviderSecrets
{
    private readonly Dictionary<string, string> _values;

    public ProviderSecrets(IReadOnlyDictionary<string, string> values) =>
        _values = new Dictionary<string, string>(values, StringComparer.Ordinal);

    public IReadOnlyCollection<string> Keys => _values.Keys;

    public string? Get(string key) => _values.GetValueOrDefault(key);

    public override string ToString() => "[redacted]";

    internal IReadOnlyDictionary<string, string> Reveal() => _values;
}

internal sealed class ProviderSecretsRedactingConverter : JsonConverter<ProviderSecrets>
{
    public override ProviderSecrets Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("Provider secrets are never deserialised from JSON.");

    public override void Write(Utf8JsonWriter writer, ProviderSecrets value, JsonSerializerOptions options) =>
        writer.WriteStringValue("[redacted]");
}

/// <summary>JSON settings for capability documents stored in the database and the provider catalogue.</summary>
public static class MarketDataJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}
