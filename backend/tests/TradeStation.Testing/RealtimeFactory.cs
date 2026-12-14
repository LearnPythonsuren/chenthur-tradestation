extern alias realtime;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradeStation.Application.MarketData;
using MarketFanout = realtime::TradeStation.Realtime.Market.MarketFanout;
using RealtimeMarker = realtime::TradeStation.Realtime.RealtimeAssemblyMarker;
using SubscriptionRegistry = realtime::TradeStation.Realtime.Market.SubscriptionRegistry;

namespace TradeStation.Testing;

/// <summary>
/// The realtime gateway, hosted next to an <see cref="ApiFactory"/>: same database, same signing key, same clock
/// and the same in-memory market bus, so a test can drive quotes from the market-data worker to a SignalR client.
/// </summary>
public sealed class RealtimeFactory(ApiFactory api, IReadOnlyDictionary<string, string?>? overrides = null)
    : WebApplicationFactory<RealtimeMarker>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = api.ConnectionString,
            ["Jwt:SigningKey"] = api.Secrets["Jwt:SigningKey"],
            ["Redis:ConnectionString"] = string.Empty,
            ["Logging:LogLevel:Default"] = "Warning",
        };
        foreach (var (key, value) in overrides ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }

        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(l => l.AddProvider(api.Logs));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(api.Clock);
            services.AddSingleton(api.Services.GetRequiredService<IMarketBus>());
        });
    }

    /// <summary>A hub client authenticated with <paramref name="accessToken"/> (null: anonymous).</summary>
    public HubConnection Connect(string? accessToken) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(Server.BaseAddress, "hubs/market"), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                if (accessToken is not null)
                {
                    o.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                }
            })
            .Build();

    /// <summary>Sends queued quotes now instead of waiting for the gateway's timer.</summary>
    public Task FlushQuotesAsync() => Services.GetRequiredService<MarketFanout>().FlushAsync(CancellationToken.None);

    /// <summary>Distinct (tenant, connection, instrument) feeds the gateway's clients watch.</summary>
    public int WatchedFeeds => Services.GetRequiredService<SubscriptionRegistry>().FeedCount;
}
