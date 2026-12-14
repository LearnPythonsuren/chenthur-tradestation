using System.Net;
using System.Text.Json;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.MarketData.GlobalDataFeeds;

namespace TradeStation.UnitTests.MarketData;

/// <summary>
/// Sample messages for the GlobalDataFeeds adapter. Field names and layout follow the vendor's public WebSockets
/// API documentation. Values marked "documented" are the documentation's own sample values; the others were
/// chosen for the test. None of these were captured from the live service (no test credentials were available).
/// </summary>
public static class GdfFixtures
{
    /// <summary>RealtimeResult. Documented: NFO, NIFTY-I, times 1776057749, BuyPrice 23772.3, SellPrice 23775.0, LTP 23775.0.</summary>
    public const string Realtime = """
        {"Exchange":"NFO","InstrumentIdentifier":"NIFTY-I","LastTradeTime":1776057749,"ServerTime":1776057749,
         "AverageTradedPrice":23741.62,"BuyPrice":23772.3,"BuyQty":75,"Close":23690.55,"High":23801.0,"Low":23655.1,
         "LastTradePrice":23775.0,"LastTradeQty":150,"Open":23701.0,"OpenInterest":11823450,"QuotationLot":75,
         "SellPrice":23775.0,"SellQty":225,"TotalQtyTraded":5182625,"Value":123049000000.0,"PreOpen":false,
         "PriceChange":84.45,"PriceChangePercentage":0.36,"OpenInterestChange":-23100,"MessageType":"RealtimeResult"}
        """;

    /// <summary>LastQuoteResult. Documented: NSE SBIN, times 1777890555/1777890556, LTP 1068.4, O 1063.6, H 1089.1, L 1063.6, C 1068.4,
    /// volume 11693211, and zero SellPrice/OpenInterest/TotalBuyQty/TotalSellQty for an equity.</summary>
    public const string LastQuote = """
        {"Exchange":"NSE","InstrumentIdentifier":"SBIN","LastTradeTime":1777890555,"ServerTime":1777890556,
         "AverageTradedPrice":1074.21,"BuyPrice":1068.4,"BuyQty":1520,"Close":1068.4,"High":1089.1,"Low":1063.6,
         "LastTradePrice":1068.4,"LastTradeQty":12,"Open":1063.6,"OpenInterest":0,"QuotationLot":1,"SellPrice":0.0,
         "SellQty":0,"TotalQtyTraded":11693211,"Value":12560906000.0,"PreOpen":false,"PriceChange":4.8,
         "PriceChangePercentage":0.45,"OpenInterestChange":0,"TotalBuyQty":0.0,"TotalSellQty":0.0,"MessageType":"LastQuoteResult"}
        """;

    /// <summary>LimitationResult. Layout and exchange names documented (CDS, MCX, NFO, NSE, NSE_IDX); the delay on MCX and
    /// the unknown exchange were added for the test.</summary>
    public const string Limitation = """
        {"GeneralParams":{"AllowedBandwidthPerHour":-1,"AllowedCallsPerHour":-1,"AllowedCallsPerMonth":-1,
           "AllowedBandwidthPerMonth":-1,"ExpirationDate":4102444800,"Enabled":true},
         "AllowedExchanges":[
           {"AllowedInstruments":-1,"DataDelay":0,"ExchangeName":"NSE"},
           {"AllowedInstruments":50,"DataDelay":0,"ExchangeName":"NFO"},
           {"AllowedInstruments":-1,"DataDelay":15,"ExchangeName":"MCX"},
           {"AllowedInstruments":-1,"DataDelay":0,"ExchangeName":"NSE_IDX"},
           {"AllowedInstruments":-1,"DataDelay":0,"ExchangeName":"XYZ"}],
         "AllowedFunctions":[{"FunctionName":"GetHistory","IsEnabled":false},{"FunctionName":"SubscribeRealtime","IsEnabled":true}],
         "HistoryLimitation":{"TickEnabled":false,"DayEnabled":true},
         "MessageType":"LimitationResult"}
        """;

    /// <summary>InstrumentsResult for NFO. Documented: identifier FUTIDX_NIFTY_28NOV2024_XX_0, trade symbol NIFTY28NOV24FUT,
    /// expiry format 25Nov2024. The option and the item without an identifier were added for the test.</summary>
    public const string Instruments = """
        {"Request":{"Exchange":"NFO","OnlyActive":true,"MessageType":"GetInstruments"},
         "Result":[
           {"Identifier":"FUTIDX_NIFTY_28NOV2024_XX_0","Name":"FUTIDX","Expiry":"28Nov2024","StrikePrice":0,"Product":"NIFTY",
            "PriceQuotationUnit":"","OptionType":"XX","ProductMonth":"NOV","UnderlyingAsset":"NIFTY","UnderlyingAssetExpiry":"",
            "IndexName":"","TradeSymbol":"NIFTY28NOV24FUT","QuotationLot":25,"Description":"","TokenNumber":"35006",
            "LowPriceRange":0,"HighPriceRange":0,"ISIN":"","Series":"","High52Week":0,"Low52Week":0},
           {"Identifier":"OPTIDX_NIFTY_28NOV2024_CE_24000","Name":"OPTIDX","Expiry":"28nov2024","StrikePrice":24000.0,"Product":"NIFTY",
            "OptionType":"CE","TradeSymbol":"NIFTY28NOV2424000CE","QuotationLot":25,"TokenNumber":43120},
           {"Name":"broken"}],
         "MessageType":"InstrumentsResult"}
        """;

    public static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}

public class GlobalDataFeedsProtocolTests
{
    [Fact]
    public void Realtime_quotes_keep_exact_decimals_and_documented_times()
    {
        Assert.True(GdfProtocol.TryParseQuote(GdfFixtures.Parse(GdfFixtures.Realtime), out var q));
        Assert.Equal("NFO", q.Exchange);
        Assert.Equal("NIFTY-I", q.Identifier);
        Assert.Equal(23775.0m, q.Payload.Last);
        Assert.Equal(23772.3m, q.Payload.Bid);
        Assert.Equal(123049000000.0m, q.Payload.Turnover);
        Assert.Equal(-23100m, q.Payload.OpenInterestChange);
        Assert.Equal(84.45m, q.Payload.Change);
        Assert.Equal(23690.55m, q.Payload.Close);
        Assert.Null(q.Payload.PreviousClose); // the vendor's Close is not assumed to be the previous close

        // Unix seconds, UTC: 1776057749 = 2026-04-13 05:22:29Z (10:52:29 in India).
        Assert.Equal(new DateTimeOffset(2026, 4, 13, 5, 22, 29, TimeSpan.Zero), q.LastTradeTimeUtc);
        Assert.Equal(q.LastTradeTimeUtc, q.ServerTimeUtc);

        // Decimals travel as strings, never through binary floating point.
        var json = q.Payload.ToJson();
        Assert.Equal(JsonValueKind.String, json.GetProperty("bid").ValueKind);
        Assert.Equal("23772.3", json.GetProperty("bid").GetString());
    }

    [Fact]
    public void A_zero_price_on_one_side_means_no_order_rather_than_a_price_of_zero()
    {
        Assert.True(GdfProtocol.TryParseQuote(GdfFixtures.Parse(GdfFixtures.LastQuote), out var q));
        Assert.Null(q.Payload.Ask);
        Assert.Equal(1068.4m, q.Payload.Bid);
        Assert.Equal(11693211m, q.Payload.Volume);
        Assert.Equal(0m, q.Payload.TotalBuyQuantity);
    }

    [Theory]
    [InlineData("""{"Exchange":"NSE","LastTradePrice":1}""")]
    [InlineData("""{"Exchange":"NSE","InstrumentIdentifier":"SBIN","LastTradePrice":"abc"}""")]
    [InlineData("""{"Exchange":"NSE","InstrumentIdentifier":"SBIN","LastTradePrice":[1]}""")]
    public void Malformed_quotes_are_rejected(string json) =>
        Assert.False(GdfProtocol.TryParseQuote(GdfFixtures.Parse(json), out _));

    [Fact]
    public void A_missing_trade_time_is_left_empty()
    {
        Assert.True(GdfProtocol.TryParseQuote(GdfFixtures.Parse("""{"Exchange":"NSE","InstrumentIdentifier":"SBIN","LastTradeTime":0,"LastTradePrice":"1068.40"}"""), out var q));
        Assert.Null(q.LastTradeTimeUtc);
        Assert.Null(q.ServerTimeUtc);
        Assert.Equal(1068.40m, q.Payload.Last);
    }

    [Fact]
    public void Limitation_lists_exchanges_delays_and_disabled_functions()
    {
        var l = GdfProtocol.ParseLimitation(GdfFixtures.Parse(GdfFixtures.Limitation));
        Assert.True(l.Enabled);
        Assert.Equal(new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero), l.ExpiresAtUtc);
        Assert.Equal(["NSE", "NFO", "MCX", "NSE_IDX", "XYZ"], l.Exchanges.Select(e => e.ExchangeName));
        Assert.True(l.IsDelayed("MCX"));
        Assert.False(l.IsDelayed("NSE"));
        Assert.Contains("GetHistory", l.DisabledFunctions);
        Assert.DoesNotContain("SubscribeRealtime", l.DisabledFunctions);
    }

    [Fact]
    public void Instruments_map_to_canonical_exchange_segment_and_type()
    {
        var nfo = GdfProtocol.FindExchange("nfo")!;
        Assert.Equal(("NSE", SegmentCodes.FuturesAndOptions), (nfo.ExchangeCode, nfo.SegmentCode));
        var items = GdfFixtures.Parse(GdfFixtures.Instruments).GetProperty("Result").EnumerateArray().ToList();

        var future = GdfProtocol.ParseInstrument(nfo, items[0])!;
        Assert.Equal("FUTIDX_NIFTY_28NOV2024_XX_0", future.ProviderSymbol);
        Assert.Equal("NIFTY28NOV24FUT", future.CanonicalSymbol);
        Assert.Equal("NIFTY28NOV24FUT", future.ProviderShortSymbol);
        Assert.Equal("35006", future.ProviderToken);
        Assert.Equal(InstrumentType.Future, future.Details.InstrumentType);
        Assert.Equal(new DateOnly(2024, 11, 28), future.Details.ExpiryDate);
        Assert.Equal(25m, future.Details.LotSize);
        Assert.Null(future.Details.StrikePrice);
        Assert.Null(future.Details.OptionType);
        Assert.Null(future.Details.TickSize); // not in the documented fields: never invented
        Assert.Equal("NIFTY", future.Details.Underlying);

        var option = GdfProtocol.ParseInstrument(nfo, items[1])!;
        Assert.Equal(InstrumentType.Option, option.Details.InstrumentType);
        Assert.Equal(OptionType.Call, option.Details.OptionType);
        Assert.Equal(24000m, option.Details.StrikePrice);
        Assert.Equal(new DateOnly(2024, 11, 28), option.Details.ExpiryDate); // lower-case month, as in the request sample
        Assert.Equal("43120", option.ProviderToken);

        Assert.Null(GdfProtocol.ParseInstrument(nfo, items[2]));
    }

    [Fact]
    public void Cash_and_index_lists_are_classified_by_segment()
    {
        var cash = GdfProtocol.ParseInstrument(GdfProtocol.FindExchange("NSE")!, GdfFixtures.Parse("""{"Identifier":"SBIN","Name":"EQ","ISIN":"INE062A01020","QuotationLot":1}"""))!;
        Assert.Equal(InstrumentType.Equity, cash.Details.InstrumentType);
        Assert.Equal(AssetClass.Equity, cash.Details.AssetClass);
        Assert.Equal("SBIN", cash.CanonicalSymbol);
        Assert.Equal("INE062A01020", cash.Details.Isin);
        Assert.Null(cash.Details.ExpiryDate);

        var index = GdfProtocol.ParseInstrument(GdfProtocol.FindExchange("NSE_IDX")!, GdfFixtures.Parse("""{"Identifier":"NIFTY 50"}"""))!;
        Assert.Equal(InstrumentType.Index, index.Details.InstrumentType);
        Assert.Equal(AssetClass.Index, index.Details.AssetClass);
        Assert.Equal((string?)"NSE", index.ExchangeCode);
        Assert.Equal(SegmentCodes.Index, index.SegmentCode);
    }

    [Theory]
    [InlineData("Access Denied. Key not found.", GdfDiagnosticKind.Fatal, ProviderErrorCodes.AuthFailed)]
    [InlineData("Key Expired.", GdfDiagnosticKind.Fatal, ProviderErrorCodes.AuthFailed)]
    [InlineData("IP address not allowed.", GdfDiagnosticKind.Fatal, ProviderErrorCodes.NotEntitled)]
    [InlineData("Access Denied. Key already in use by other session.", GdfDiagnosticKind.Fatal, ProviderErrorCodes.SessionLimit)]
    [InlineData("Data for requested exchange is disabled.", GdfDiagnosticKind.RequestRejected, ProviderErrorCodes.NotEntitled)]
    [InlineData("Reached instrument limitation.", GdfDiagnosticKind.RequestRejected, ProviderErrorCodes.SubscriptionLimit)]
    [InlineData("Calls per hour are limited.", GdfDiagnosticKind.RequestRejected, ProviderErrorCodes.RateLimited)]
    [InlineData("  Welcome!  ", GdfDiagnosticKind.Ignore, null)]
    [InlineData("Something new from the vendor", GdfDiagnosticKind.Unrecognised, null)]
    public void Plain_text_diagnostics_are_classified(string text, GdfDiagnosticKind kind, string? code)
    {
        var d = GdfProtocol.Classify(text);
        Assert.Equal(kind, d.Kind);
        Assert.Equal(code, d.Error?.Code);
        if (d.Error is { } error)
        {
            Assert.DoesNotContain(text.Trim(), error.Message, StringComparison.Ordinal); // our own wording only
            Assert.False(error.IsRetryable && kind == GdfDiagnosticKind.Fatal);
        }
    }

    [Fact]
    public void Requests_use_the_documented_message_names()
    {
        Assert.Equal("""{"MessageType":"SubscribeRealtime","Exchange":"NFO","InstrumentIdentifier":"NIFTY-I","Unsubscribe":false}""",
            JsonSerializer.Serialize(GdfProtocol.SubscribeRealtime("NFO", "NIFTY-I", unsubscribe: false)));
        Assert.Equal("""{"MessageType":"GetInstruments","Exchange":"NSE","OnlyActive":true,"detailedInfo":true}""",
            JsonSerializer.Serialize(GdfProtocol.GetInstruments("NSE")));
        Assert.Equal("""{"MessageType":"Authenticate","Password":"k"}""", JsonSerializer.Serialize(GdfProtocol.Authenticate("k")));
    }
}

public class GdfEndpointGuardTests
{
    [Theory]
    [InlineData("wss://feed.example.com:4575")]
    [InlineData("ws://feed.example.com:4575/")]
    [InlineData("  wss://feed.example.com  ")]
    public void Accepts_websocket_addresses(string value) =>
        Assert.Equal("feed.example.com", GdfEndpointGuard.Parse(value, requireEncrypted: false).Host);

    [Theory]
    [InlineData("")]
    [InlineData("feed.example.com:4575")]
    [InlineData("https://feed.example.com")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ws://user:pass@feed.example.com")]
    [InlineData("ws://feed.example.com/?accessKey=secret")]
    [InlineData("ws://feed.example.com/#x")]
    public void Rejects_other_addresses(string value)
    {
        var ex = Assert.Throws<ProviderException>(() => GdfEndpointGuard.Parse(value, requireEncrypted: false));
        Assert.Equal(ProviderErrorCodes.InvalidConfiguration, ex.Code);
        Assert.False(ex.IsRetryable);
    }

    [Fact]
    public void Can_require_encryption()
    {
        Assert.Throws<ProviderException>(() => GdfEndpointGuard.Parse("ws://feed.example.com", requireEncrypted: true));
        Assert.NotNull(GdfEndpointGuard.Parse("wss://feed.example.com", requireEncrypted: true));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.20.0.5")]
    [InlineData("192.168.1.10")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("2001:db8::1")]
    public void Private_and_reserved_addresses_are_not_public(string address) =>
        Assert.False(GdfEndpointGuard.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("103.21.244.1")]
    [InlineData("2606:4700:4700::1111")]
    public void Public_addresses_are_public(string address) =>
        Assert.True(GdfEndpointGuard.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task Resolving_to_a_private_address_is_refused_unless_allowed()
    {
        var uri = GdfEndpointGuard.Parse("ws://127.0.0.1:4575", requireEncrypted: false);
        var ex = await Assert.ThrowsAsync<ProviderException>(() => GdfEndpointGuard.ResolveAsync(uri, allowPrivateNetwork: false, CancellationToken.None));
        Assert.Equal(ProviderErrorCodes.InvalidConfiguration, ex.Code);

        var allowed = await GdfEndpointGuard.ResolveAsync(uri, allowPrivateNetwork: true, CancellationToken.None);
        Assert.Equal([IPAddress.Loopback], allowed.Addresses);
        Assert.False(allowed.IsEncrypted);
    }

    [Fact]
    public async Task Host_names_that_resolve_to_loopback_are_refused()
    {
        var uri = GdfEndpointGuard.Parse("ws://localhost:4575", requireEncrypted: false);
        await Assert.ThrowsAsync<ProviderException>(() => GdfEndpointGuard.ResolveAsync(uri, allowPrivateNetwork: false, CancellationToken.None));
    }
}
