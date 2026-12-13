namespace TradeStation.Domain.MarketData;

/// <summary>
/// One data permission (exchange, segment, data type) that a provider connection holds. This is the client's
/// contract with the data vendor, not a software licence feature; both must allow a use (spec §3.2).
/// </summary>
public sealed class ProviderEntitlement
{
    private ProviderEntitlement()
    {
        ExchangeCode = string.Empty;
        SegmentCode = string.Empty;
    }

    public ProviderEntitlement(
        Guid id,
        Guid tenantId,
        Guid providerConnectionId,
        string exchangeCode,
        string segmentCode,
        MarketDataType dataType,
        EntitlementStatus status,
        DateTimeOffset validFrom,
        DateTimeOffset? validTo,
        EntitlementSource source,
        DateTimeOffset? verifiedAt)
    {
        Id = id;
        TenantId = tenantId;
        ProviderConnectionId = providerConnectionId;
        ExchangeCode = exchangeCode.Trim().ToUpperInvariant();
        SegmentCode = segmentCode.Trim().ToUpperInvariant();
        DataType = dataType;
        Status = status;
        ValidFrom = validFrom;
        ValidTo = validTo;
        Source = source;
        VerifiedAt = verifiedAt;
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid ProviderConnectionId { get; private set; }

    public string ExchangeCode { get; private set; }

    public string SegmentCode { get; private set; }

    public MarketDataType DataType { get; private set; }

    public EntitlementStatus Status { get; private set; }

    public DateTimeOffset ValidFrom { get; private set; }

    public DateTimeOffset? ValidTo { get; private set; }

    public EntitlementSource Source { get; private set; }

    public DateTimeOffset? VerifiedAt { get; private set; }

    /// <summary>Active and inside its validity window (start inclusive, end exclusive).</summary>
    public bool IsEffective(DateTimeOffset now) =>
        Status == EntitlementStatus.Active && ValidFrom <= now && (ValidTo is null || now < ValidTo);
}

/// <summary>Decides whether a connection's entitlements allow a use. Fails closed: no matching row, no access.</summary>
public static class EntitlementPolicy
{
    public static bool Allows(
        IEnumerable<ProviderEntitlement> entitlements,
        string exchangeCode,
        string segmentCode,
        MarketDataType dataType,
        DateTimeOffset now)
    {
        var exchange = exchangeCode.Trim().ToUpperInvariant();
        var segment = segmentCode.Trim().ToUpperInvariant();
        return entitlements.Any(e =>
            e.DataType == dataType
            && string.Equals(e.ExchangeCode, exchange, StringComparison.Ordinal)
            && string.Equals(e.SegmentCode, segment, StringComparison.Ordinal)
            && e.IsEffective(now));
    }

    /// <summary>Exchange to segment codes that have at least one effective entitlement.</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> EffectiveSegments(IEnumerable<ProviderEntitlement> entitlements, DateTimeOffset now) =>
        entitlements.Where(e => e.IsEffective(now))
            .GroupBy(e => e.ExchangeCode, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlySet<string>)g.Select(e => e.SegmentCode).ToHashSet(StringComparer.Ordinal),
                StringComparer.Ordinal);
}
