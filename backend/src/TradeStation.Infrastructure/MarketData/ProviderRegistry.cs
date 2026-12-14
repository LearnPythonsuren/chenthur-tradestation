using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>Adapters registered in this build, plus listed-only providers that have no adapter yet.</summary>
public sealed class ProviderRegistry : IProviderRegistry
{
    private readonly Dictionary<string, IMarketDataProvider> _adapters;
    private readonly Dictionary<string, ProviderDescriptor> _descriptors;

    public ProviderRegistry(IEnumerable<IMarketDataProvider> adapters, IOptions<MarketDataOptions> options)
    {
        _adapters = adapters
            .Where(a => a.Descriptor.Code switch
            {
                MockMarketDataProvider.Code => options.Value.MockProviderEnabled,
                GlobalDataFeedsProvider.Code => options.Value.GlobalDataFeeds.Enabled,
                _ => true,
            })
            .ToDictionary(a => a.Descriptor.Code, StringComparer.OrdinalIgnoreCase);
        _descriptors = _adapters.Values.Select(a => a.Descriptor)
            .DistinctBy(d => d.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(d => d.Code, StringComparer.OrdinalIgnoreCase);
        Descriptors = [.. _descriptors.Values.OrderBy(d => d.Code, StringComparer.Ordinal)];
    }

    public IReadOnlyList<ProviderDescriptor> Descriptors { get; }

    public ProviderDescriptor? Find(string code) => _descriptors.GetValueOrDefault(code.Trim());

    public IMarketDataProvider? GetAdapter(string code) => _adapters.GetValueOrDefault(code.Trim());
}
