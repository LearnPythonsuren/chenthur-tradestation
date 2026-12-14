using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.MarketData;

namespace TradeStation.IntegrationTests;

/// <summary>
/// The GlobalDataFeeds adapter against a local stand-in server that speaks the documented protocol. This checks
/// the adapter's own behaviour (requests, answers, diagnostics, session loss); it does not prove compatibility
/// with the real service, which has not been tested (no credentials were available).
/// </summary>
public sealed class GlobalDataFeedsAdapterTests : IAsyncLifetime
{
    private const string Key = "test-key-0123456789";
    private readonly FakeGdfServer _server = new(Key);
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _connection = Guid.NewGuid();
    private GlobalDataFeedsProvider _adapter = null!;

    public async Task InitializeAsync()
    {
        await _server.StartAsync();
        _adapter = new GlobalDataFeedsProvider(
            Options.Create(new MarketDataOptions { GlobalDataFeeds = { AllowPrivateNetworkEndpoints = true, RequestTimeoutSeconds = 5 } }),
            TimeProvider.System,
            NullLoggerFactory.Instance);
    }

    public Task DisposeAsync() => _server.DisposeAsync().AsTask();

    [Fact]
    public async Task Test_reports_entitlements_from_the_plan()
    {
        var result = await _adapter.TestConnectionAsync(Config(Key), CancellationToken.None);
        Assert.True(result.Succeeded, result.Message);
        Assert.Contains("Delayed data: MCX", result.Message, StringComparison.Ordinal);
        Assert.Contains("not encrypted", result.Message, StringComparison.Ordinal);

        // Documented exchange codes only (XYZ is ignored), mapped to canonical exchange and segment.
        var segments = result.Entitlements.Select(e => $"{e.ExchangeCode}|{e.SegmentCode}").Distinct().Order().ToList();
        Assert.Equal(["MCX|COMMODITY", "NSE|CASH", "NSE|FO", "NSE|INDEX"], segments);
        Assert.Contains(result.Entitlements, e => e is { ExchangeCode: "NSE", SegmentCode: "CASH", DataType: MarketDataType.Quote });
        Assert.All(result.Entitlements, e => Assert.Equal(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero), e.ValidTo));

        Assert.Equal(["Authenticate", "GetLimitation"], _server.Received.Select(MessageType));
        Assert.Equal(Key, JsonDocument.Parse(_server.Received[0]).RootElement.GetProperty("Password").GetString());
    }

    [Fact]
    public async Task A_rejected_key_fails_without_echoing_the_vendor_text()
    {
        var ex = await Assert.ThrowsAsync<ProviderException>(() => _adapter.TestConnectionAsync(Config("wrong-key-000"), CancellationToken.None));
        Assert.Equal(ProviderErrorCodes.AuthFailed, ex.Code);
        Assert.False(ex.IsRetryable);
        Assert.Equal("GlobalDataFeeds rejected the API key.", ex.Message);
    }

    [Fact]
    public async Task Private_endpoints_are_refused_by_default()
    {
        var strict = new GlobalDataFeedsProvider(Options.Create(new MarketDataOptions()), TimeProvider.System, NullLoggerFactory.Instance);
        var ex = await Assert.ThrowsAsync<ProviderException>(() => strict.TestConnectionAsync(Config(Key), CancellationToken.None));
        Assert.Equal(ProviderErrorCodes.InvalidConfiguration, ex.Code);
        Assert.Empty(_server.Received); // nothing was sent anywhere
    }

    [Fact]
    public async Task Session_subscribes_streams_lists_instruments_and_ends_when_the_key_is_used_elsewhere()
    {
        await using var session = await _adapter.ConnectAsync(Config(Key), CancellationToken.None);
        var instrument = Guid.NewGuid();
        await session.SubscribeAsync([new InstrumentSubscription(instrument, "NSE", "FO", "NFO", "NIFTY-I", [MarketDataType.Quote])], CancellationToken.None);
        await _server.WaitForAsync("SubscribeRealtime");
        var subscribe = JsonDocument.Parse(_server.Received[^1]).RootElement;
        Assert.Equal("NFO", subscribe.GetProperty("Exchange").GetString());
        Assert.Equal("NIFTY-I", subscribe.GetProperty("InstrumentIdentifier").GetString());
        Assert.False(subscribe.GetProperty("Unsubscribe").GetBoolean());

        // Instrument lists come through the same session (one session per key).
        var source = Assert.IsAssignableFrom<IInstrumentSource>(session);
        Assert.Equal("NFO", source.ListCodeFor("NSE", "FO"));
        Assert.Null(source.ListCodeFor("MOCK", "CASH"));
        var list = await source.GetInstrumentsAsync("NFO", CancellationToken.None);
        Assert.Equal(["NIFTY28NOV24FUT", "NIFTY28NOV2424000CE"], list.Select(i => i.CanonicalSymbol));

        await using var events = session.ReadEventsAsync(CancellationToken.None).GetAsyncEnumerator();
        await _server.SendAsync(Fixtures.Realtime);
        await _server.SendAsync("""{"Exchange":"NFO","InstrumentIdentifier":"OTHER","LastTradePrice":1,"MessageType":"RealtimeResult"}""");
        await _server.SendAsync("Reached instrument limitation.");
        await _server.SendAsync(Fixtures.Realtime);

        Assert.True(await events.MoveNextAsync());
        var quote = events.Current;
        Assert.Equal(MarketEventType.Quote, quote.EventType);
        Assert.Equal(instrument, quote.InstrumentId);
        Assert.Equal(_tenant, quote.TenantId);
        Assert.Equal(_connection, quote.ProviderConnectionId);
        Assert.Equal("NSE", quote.ExchangeCode);
        Assert.Equal(new DateTimeOffset(2026, 4, 13, 5, 22, 29, TimeSpan.Zero), quote.ExchangeTimestampUtc);
        Assert.Null(quote.SequenceNumber);
        Assert.Equal(QualityFlags.NoSequenceNumber, quote.QualityFlags);
        Assert.Equal("23775.0", QuotePayload.FromJson(quote.Payload)!.Last!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // The unsubscribed instrument is dropped; the limit diagnostic arrives as a notice in our own words.
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(MarketEventType.Control, events.Current.EventType);
        Assert.Equal("The instrument limit of your GlobalDataFeeds plan is reached.", events.Current.Payload.GetProperty("notice").GetString());
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(MarketEventType.Quote, events.Current.EventType);

        await _server.SendAsync("Access Denied. Key already in use by other session.");
        var ended = await Assert.ThrowsAsync<ProviderException>(async () => await events.MoveNextAsync());
        Assert.Equal(ProviderErrorCodes.SessionLimit, ended.Code);
        Assert.False(ended.IsRetryable); // reconnecting would just take the key back from the other session
    }

    [Fact]
    public async Task Delayed_exchanges_are_labelled()
    {
        await using var session = await _adapter.ConnectAsync(Config(Key), CancellationToken.None);
        await session.SubscribeAsync([new InstrumentSubscription(Guid.NewGuid(), "MCX", "COMMODITY", "MCX", "GOLD-I", [MarketDataType.Quote])], CancellationToken.None);
        await _server.WaitForAsync("SubscribeRealtime");
        await using var events = session.ReadEventsAsync(CancellationToken.None).GetAsyncEnumerator();
        await _server.SendAsync("""{"Exchange":"MCX","InstrumentIdentifier":"GOLD-I","LastTradePrice":71250,"MessageType":"RealtimeResult"}""");
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(QualityFlags.NoSequenceNumber | QualityFlags.NoExchangeTimestamp | QualityFlags.Delayed, events.Current.QualityFlags);
        Assert.Null(events.Current.ExchangeTimestampUtc);
    }

    [Fact]
    public async Task A_dropped_connection_ends_the_session_as_retryable()
    {
        await using var session = await _adapter.ConnectAsync(Config(Key), CancellationToken.None);
        await using var events = session.ReadEventsAsync(CancellationToken.None).GetAsyncEnumerator();
        _server.Abort();
        var ex = await Assert.ThrowsAsync<ProviderException>(async () => await events.MoveNextAsync());
        Assert.True(ex.IsRetryable);
    }

    private ProviderConnectionConfig Config(string key) => new(
        _connection, _tenant, GlobalDataFeedsProvider.Code, ProviderEnvironment.Live,
        new Dictionary<string, string> { ["endpoint"] = _server.Endpoint },
        new ProviderSecrets(new Dictionary<string, string> { ["apiKey"] = key }));

    private static string? MessageType(string json) => JsonDocument.Parse(json).RootElement.GetProperty("MessageType").GetString();

    /// <summary>Copies of the unit-test fixtures (documented field names; not captured live).</summary>
    private static class Fixtures
    {
        public const string Realtime = """
            {"Exchange":"NFO","InstrumentIdentifier":"NIFTY-I","LastTradeTime":1776057749,"ServerTime":1776057749,
             "BuyPrice":23772.3,"BuyQty":75,"LastTradePrice":23775.0,"SellPrice":23775.0,"SellQty":225,"MessageType":"RealtimeResult"}
            """;
    }
}

/// <summary>A stand-in for the GlobalDataFeeds WebSockets endpoint, following the documented message formats.</summary>
internal sealed class FakeGdfServer(string key) : IAsyncDisposable
{
    private const string Limitation = """
        {"GeneralParams":{"ExpirationDate":4102444800,"Enabled":true},
         "AllowedExchanges":[{"AllowedInstruments":-1,"DataDelay":0,"ExchangeName":"NSE"},{"AllowedInstruments":50,"DataDelay":0,"ExchangeName":"NFO"},
           {"AllowedInstruments":-1,"DataDelay":15,"ExchangeName":"MCX"},{"AllowedInstruments":-1,"DataDelay":0,"ExchangeName":"NSE_IDX"},
           {"AllowedInstruments":-1,"DataDelay":0,"ExchangeName":"XYZ"}],
         "AllowedFunctions":[],"MessageType":"LimitationResult"}
        """;

    private const string Instruments = """
        {"Request":{"Exchange":"NFO","OnlyActive":true,"MessageType":"GetInstruments"},"Result":[
          {"Identifier":"FUTIDX_NIFTY_28NOV2024_XX_0","Name":"FUTIDX","Expiry":"28Nov2024","StrikePrice":0,"Product":"NIFTY","OptionType":"XX","TradeSymbol":"NIFTY28NOV24FUT","QuotationLot":25,"TokenNumber":"35006"},
          {"Identifier":"OPTIDX_NIFTY_28NOV2024_CE_24000","Name":"OPTIDX","Expiry":"28Nov2024","StrikePrice":24000,"Product":"NIFTY","OptionType":"CE","TradeSymbol":"NIFTY28NOV2424000CE","QuotationLot":25,"TokenNumber":"43120"}],
         "MessageType":"InstrumentsResult"}
        """;

    private readonly ConcurrentQueue<string> _received = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private WebApplication? _app;
    private WebSocket? _socket;

    public string Endpoint { get; private set; } = string.Empty;

    public IReadOnlyList<string> Received => [.. _received];

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.UseWebSockets();
        _app.Run(async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            _socket = socket;
            await ServeAsync(socket, context.RequestAborted);
        });
        await _app.StartAsync();
        var address = _app.Urls.First();
        Endpoint = "ws://" + new Uri(address).Authority + "/";
    }

    public async Task SendAsync(string text)
    {
        var socket = _socket ?? throw new InvalidOperationException("No client connected.");
        await _sendLock.WaitAsync();
        try
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public void Abort()
    {
        try
        {
            _socket?.Abort();
        }
        catch (ObjectDisposedException)
        {
            // The request already ended.
        }
    }

    public async Task WaitForAsync(string messageType)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            if (_received.Any(m => m.Contains($"\"MessageType\":\"{messageType}\"", StringComparison.Ordinal)))
            {
                return;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException($"The fake server did not receive {messageType}.");
    }

    public async ValueTask DisposeAsync()
    {
        Abort();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        _sendLock.Dispose();
    }

    private async Task ServeAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        var authenticated = false;
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                var text = Encoding.UTF8.GetString(buffer, 0, result.Count);
                _received.Enqueue(text);
                var request = JsonDocument.Parse(text).RootElement;
                switch (request.GetProperty("MessageType").GetString())
                {
                    case "Authenticate" when request.GetProperty("Password").GetString() == key:
                        authenticated = true;
                        await SendAsync("""{"Complete":true,"Message":"Welcome!","MessageType":"AuthenticateResult"}""");
                        await SendAsync("""{"Result":true,"MessageType":"AllowVMRunningResult"}""");
                        break;
                    case "Authenticate":
                        await SendAsync("Access Denied. Key not found.");
                        break;
                    case "GetLimitation" when authenticated:
                        await SendAsync(Limitation);
                        break;
                    case "GetInstruments" when authenticated:
                        await SendAsync(Instruments);
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // Client went away.
        }
    }
}
