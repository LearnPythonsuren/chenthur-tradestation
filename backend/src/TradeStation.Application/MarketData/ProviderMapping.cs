using System.Text.Json;
using TradeStation.Contracts.MarketData;
using TradeStation.Domain.MarketData;

namespace TradeStation.Application.MarketData;

internal static class ProviderMapping
{
    public static ProviderDto ToDto(ProviderDescriptor d, bool enabled) => new(
        d.Code,
        d.DisplayName,
        d.Type.ToString(),
        d.Description,
        d.Availability.ToString(),
        d.AvailabilityNote,
        enabled && d.Availability.IsUsable(),
        d.IsSynthetic,
        d.DocumentationUrl,
        d.Environments.Select(e => e.ToString()).ToList(),
        d.Fields.Select(f => new ProviderFieldDto(f.Key, f.Label, f.Kind == ProviderFieldKind.Secret ? "secret" : "text", f.Required, f.MinLength, f.MaxLength, f.Help)).ToList(),
        d.TestOpensSession && d.Capabilities.Limits.MaxSessionsPerConnection == 1);

    public static ProviderCapabilitiesDto ToDto(string providerCode, bool synthetic, ProviderCapabilities c) => new(
        providerCode,
        synthetic,
        c.DataTypes.Select(t => t.ToString()).ToList(),
        c.Exchanges.Select(e => new ExchangeCapabilityDto(
            e.Code,
            e.Name,
            e.Segments.Select(s => new SegmentCapabilityDto(s.Code, s.Name, s.DataTypes.Select(t => t.ToString()).ToList())).ToList())).ToList(),
        new ProviderLimitsDto(c.Limits.MaxSessionsPerConnection, c.Limits.MaxSubscriptions, c.Limits.MaxSubscriptionsPerRequest, c.Limits.RequestsPerSecond),
        c.SupportsMultiplexedSession,
        c.ProvidesExchangeTimestamps,
        c.ProvidesSequenceNumbers);

    public static ProviderConnectionDto ToDto(ProviderConnection c, ProviderDescriptor? d) => new(
        c.Id,
        c.ProviderCode,
        d?.DisplayName ?? c.ProviderCode,
        d?.IsSynthetic ?? false,
        c.DisplayName,
        c.Environment.ToString(),
        c.Status.ToString(),
        c.DesiredState.ToString(),
        new Dictionary<string, string>(c.Settings),
        new Dictionary<string, string>(c.CredentialHints),
        c.CredentialsUpdatedAt,
        c.SelectedSegments.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value),
        LastTest(c),
        c.LastConnectedAt,
        c.LastDisconnectedAt,
        LastError(c),
        c.CreatedAt,
        c.UpdatedAt);

    public static ConnectionTestSummaryDto? LastTest(ProviderConnection c) =>
        c.LastTestedAt is { } at ? new ConnectionTestSummaryDto(at, c.LastTestSucceeded == true, c.LastTestErrorCode, c.LastTestMessage, c.LastTestLatencyMs) : null;

    public static ConnectionErrorDto? LastError(ProviderConnection c) =>
        c.LastErrorCode is { } code && c.LastErrorAt is { } at ? new ConnectionErrorDto(code, c.LastErrorMessage, at) : null;

    public static RateLimitDto? ToDto(RateLimitStatus? r) => r is null ? null : new RateLimitDto(r.Scope, r.Limit, r.Remaining, r.ResetsAt);

    public static RateLimitStatus? ReadRateLimit(string? json) =>
        string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<RateLimitStatus>(json, MarketDataJson.Options);

    public static ProviderCapabilities? ReadCapabilities(string? json) =>
        string.IsNullOrEmpty(json) ? null : JsonSerializer.Deserialize<ProviderCapabilities>(json, MarketDataJson.Options);

    public static ProviderEntitlementDto ToDto(ProviderEntitlement e, DateTimeOffset now) => new(
        e.Id,
        e.ExchangeCode,
        e.SegmentCode,
        e.DataType.ToString(),
        e.Status.ToString(),
        e.ValidFrom,
        e.ValidTo,
        e.Source.ToString(),
        e.VerifiedAt,
        e.IsEffective(now));
}
