using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Catalogue entry only. Spec §5.4 requires this adapter to be built against GlobalDataFeeds' current official
/// API documentation and real test credentials, from authorised sample messages. None of these have been
/// supplied, so no endpoint, field name, message format or entitlement is assumed here: the provider is listed as
/// "documentation required" and cannot be connected.
/// </summary>
public static class GlobalDataFeedsProvider
{
    public const string Code = "GLOBALDATAFEEDS";

    public static readonly ProviderDescriptor Descriptor = new(
        Code,
        "GlobalDataFeeds",
        "Indian market data vendor. Planned as the first real provider adapter.",
        ProviderType.MarketData,
        ProviderAvailability.DocumentationRequired,
        "Not available yet. Building this adapter needs GlobalDataFeeds' current official API documentation, test credentials from you, and confirmation that your data agreement allows this use.",
        IsSynthetic: false,
        DocumentationUrl: null,
        Environments: [],
        Fields: [],
        Capabilities: ProviderCapabilities.None);
}
