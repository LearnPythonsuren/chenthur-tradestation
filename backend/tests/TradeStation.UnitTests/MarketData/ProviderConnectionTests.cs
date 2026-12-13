using TradeStation.Domain.Common;
using TradeStation.Domain.MarketData;
using TradeStation.Domain.Security;

namespace TradeStation.UnitTests.MarketData;

public class ProviderConnectionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 13, 4, 0, 0, TimeSpan.Zero);

    private static ProviderConnection NewConnection() => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "mock", "  Primary feed ", ProviderEnvironment.Sandbox,
        new Dictionary<string, string> { ["clientId"] = "c-1" }, Encrypted(), new Dictionary<string, string> { ["apiKey"] = "…abcd" }, T0);

    private static EncryptedValue Encrypted() => new([1, 2, 3], new byte[12], new byte[16], "v1");

    [Fact]
    public void A_new_connection_is_untested_and_not_wanted()
    {
        var c = NewConnection();
        Assert.Equal(ProviderConnectionStatus.Untested, c.Status);
        Assert.Equal(ConnectionDesiredState.Disconnected, c.DesiredState);
        Assert.Equal("MOCK", c.ProviderCode);
        Assert.Equal("Primary feed", c.DisplayName);
        Assert.False(c.IsActive);
        Assert.False(c.HasCurrentSuccessfulTest);
    }

    [Fact]
    public void Connecting_requires_a_successful_test_of_the_current_credentials()
    {
        var c = NewConnection();
        Assert.Equal("CONNECTION_NOT_VERIFIED", Assert.Throws<DomainException>(() => c.RequestConnect(T0)).Code);

        c.RecordTestResult(false, "PROVIDER_AUTH_FAILED", "Rejected.", 40, null, T0.AddMinutes(1));
        Assert.Equal(ProviderConnectionStatus.TestFailed, c.Status);
        Assert.Throws<DomainException>(() => c.RequestConnect(T0.AddMinutes(1)));

        c.RecordTestResult(true, null, "OK", 40, "{}", T0.AddMinutes(2));
        Assert.Equal(ProviderConnectionStatus.Verified, c.Status);
        Assert.True(c.RequestConnect(T0.AddMinutes(3)));
        Assert.Equal(ProviderConnectionStatus.Connecting, c.Status);
        Assert.Equal(ConnectionDesiredState.Connected, c.DesiredState);
        Assert.False(c.RequestConnect(T0.AddMinutes(4)));
    }

    [Fact]
    public void A_test_while_a_session_is_wanted_updates_only_the_test_fields()
    {
        var c = NewConnection();
        c.RecordTestResult(true, null, "OK", 10, "{}", T0);
        c.RequestConnect(T0);
        c.RecordTestResult(false, "PROVIDER_TIMEOUT", "Slow.", 15000, null, T0.AddMinutes(1));
        Assert.Equal(ProviderConnectionStatus.Connecting, c.Status);
        Assert.False(c.LastTestSucceeded);
        Assert.Equal("{}", c.CapabilitiesJson);
    }

    [Fact]
    public void Credentials_cannot_be_replaced_while_active_and_replacing_them_voids_the_last_test()
    {
        var c = NewConnection();
        c.RecordTestResult(true, null, "OK", 10, "{}", T0);
        c.RequestConnect(T0);
        Assert.Equal("CONNECTION_ACTIVE", Assert.Throws<DomainException>(() => c.ReplaceCredentials(Encrypted(), [], [], T0)).Code);

        Assert.True(c.RequestDisconnect(T0.AddMinutes(1)));
        Assert.Equal(ProviderConnectionStatus.Disconnected, c.Status); // no worker held the session
        c.ReplaceCredentials(Encrypted(), new Dictionary<string, string>(), new Dictionary<string, string>(), T0.AddMinutes(2));
        Assert.Equal(ProviderConnectionStatus.Untested, c.Status);
        Assert.False(c.HasCurrentSuccessfulTest);
        Assert.Null(c.CapabilitiesJson);
        Assert.Throws<DomainException>(() => c.RequestConnect(T0.AddMinutes(3)));
    }

    [Fact]
    public void Disconnecting_an_idle_connection_is_a_no_op()
    {
        var c = NewConnection();
        Assert.False(c.RequestDisconnect(T0));
        Assert.Equal(ProviderConnectionStatus.Untested, c.Status);
    }

    [Fact]
    public void Error_messages_are_truncated()
    {
        var c = NewConnection();
        c.RecordTestResult(false, "X", new string('x', 1000), 1, null, T0);
        Assert.Equal(ProviderConnection.MaxErrorMessageLength, c.LastTestMessage!.Length);
    }

    [Fact]
    public void Selected_segments_are_normalised()
    {
        var c = NewConnection();
        c.SelectSegments(new Dictionary<string, List<string>> { [" mock "] = ["fo", "CASH", "fo"] }, T0);
        Assert.Equal(["CASH", "FO"], c.SelectedSegments["MOCK"]);
    }
}

public class EntitlementPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 4, 0, 0, TimeSpan.Zero);

    private static ProviderEntitlement E(
        string exchange = "NSE", string segment = "CASH", MarketDataType type = MarketDataType.Quote,
        EntitlementStatus status = EntitlementStatus.Active, DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), exchange, segment, type, status, from ?? Now.AddDays(-1), to, EntitlementSource.ProviderReported, Now);

    [Fact]
    public void Allows_only_an_exact_effective_match()
    {
        var rows = new[] { E() };
        Assert.True(EntitlementPolicy.Allows(rows, "nse", " cash ", MarketDataType.Quote, Now));
        Assert.False(EntitlementPolicy.Allows(rows, "NSE", "CASH", MarketDataType.Depth, Now));
        Assert.False(EntitlementPolicy.Allows(rows, "NSE", "FO", MarketDataType.Quote, Now));
        Assert.False(EntitlementPolicy.Allows(rows, "BSE", "CASH", MarketDataType.Quote, Now));
    }

    [Fact]
    public void Fails_closed_without_entitlements_or_when_inactive_or_outside_the_window()
    {
        Assert.False(EntitlementPolicy.Allows([], "NSE", "CASH", MarketDataType.Quote, Now));
        Assert.False(EntitlementPolicy.Allows([E(status: EntitlementStatus.Inactive)], "NSE", "CASH", MarketDataType.Quote, Now));
        Assert.False(EntitlementPolicy.Allows([E(from: Now.AddSeconds(1))], "NSE", "CASH", MarketDataType.Quote, Now));
        Assert.False(EntitlementPolicy.Allows([E(to: Now)], "NSE", "CASH", MarketDataType.Quote, Now)); // end is exclusive
        Assert.True(EntitlementPolicy.Allows([E(from: Now, to: Now.AddSeconds(1))], "NSE", "CASH", MarketDataType.Quote, Now));
    }

    [Fact]
    public void Effective_segments_group_by_exchange()
    {
        var segments = EntitlementPolicy.EffectiveSegments(
            [E(), E(segment: "FO"), E(exchange: "BSE"), E(exchange: "MCX", status: EntitlementStatus.Inactive)], Now);
        Assert.Equal(["CASH", "FO"], segments["NSE"].Order());
        Assert.Equal(["CASH"], segments["BSE"]);
        Assert.False(segments.ContainsKey("MCX"));
    }
}
