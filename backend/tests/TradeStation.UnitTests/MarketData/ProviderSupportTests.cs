using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TradeStation.Application.Common;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.MarketData;
using TradeStation.Infrastructure.Security;

namespace TradeStation.UnitTests.MarketData;

public class ReconnectPolicyTests
{
    [Theory]
    [InlineData(1, 1000)]
    [InlineData(2, 2000)]
    [InlineData(3, 4000)]
    [InlineData(6, 32000)]
    [InlineData(7, 60000)]
    [InlineData(1000, 60000)]
    public void Delay_is_between_half_and_all_of_the_capped_exponential_ceiling(int attempt, int ceilingMs)
    {
        var random = new Random(1);
        for (var i = 0; i < 200; i++)
        {
            var d = ReconnectPolicy.Delay(attempt, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60), random).TotalMilliseconds;
            Assert.InRange(d, ceilingMs / 2.0, ceilingMs);
        }
    }

    [Fact]
    public void Attempts_below_one_count_as_the_first()
    {
        var d = ReconnectPolicy.Delay(0, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(60), new Random(1));
        Assert.InRange(d.TotalSeconds, 1, 2);
    }
}

public class ProviderFieldValidatorTests
{
    private static readonly ProviderDescriptor Mock = MockMarketDataProvider.DescriptorValue;

    [Fact]
    public void Accepts_valid_fields_and_trims_them()
    {
        var v = ProviderFieldValidator.Validate(Mock,
            new Dictionary<string, string> { ["clientId"] = " c-1 " },
            new Dictionary<string, string> { ["apiKey"] = "mock_key_123\n", ["apiSecret"] = "secret-value" });
        Assert.Equal("c-1", v.Settings["clientId"]);
        Assert.Equal("mock_key_123", v.Secrets["apiKey"]);
    }

    [Fact]
    public void Optional_blank_fields_are_left_out()
    {
        var v = ProviderFieldValidator.Validate(Mock, new Dictionary<string, string> { ["clientId"] = "  " },
            new Dictionary<string, string> { ["apiKey"] = "mock_key", ["apiSecret"] = "secret-value" });
        Assert.Empty(v.Settings);
    }

    [Fact]
    public void Rejects_missing_unknown_and_misplaced_fields_without_echoing_values()
    {
        const string secret = "mock_THIS_MUST_NOT_ECHO";
        var ex = Assert.Throws<AppException>(() => ProviderFieldValidator.Validate(Mock,
            new Dictionary<string, string> { ["apiKey"] = secret, ["region"] = "x" },
            new Dictionary<string, string> { ["apiSecret"] = "short" }));
        Assert.Equal("VALIDATION_FAILED", ex.Code);
        var details = ex.Details!;
        Assert.Contains("settings.apiKey", details.Keys); // a secret sent as a plain setting is refused
        Assert.Contains("settings", details.Keys); // unknown name: reported without repeating it
        Assert.DoesNotContain("region", string.Join(' ', details.SelectMany(d => d.Value)), StringComparison.Ordinal);
        Assert.Contains("secrets.apiKey", details.Keys); // required
        Assert.Contains("secrets.apiSecret", details.Keys); // too short
        Assert.DoesNotContain(details.Values.SelectMany(v => v), m => m.Contains(secret, StringComparison.Ordinal));
    }

    [Fact]
    public void Rejects_control_characters_and_overlong_values()
    {
        var ex = Assert.Throws<AppException>(() => ProviderFieldValidator.Validate(Mock, null,
            new Dictionary<string, string> { ["apiKey"] = "mock_a\u0000b", ["apiSecret"] = new string('s', 201) }));
        Assert.Contains("secrets.apiKey", ex.Details!.Keys);
        Assert.Contains("secrets.apiSecret", ex.Details!.Keys);
    }
}

public class ProviderCredentialVaultTests
{
    private static AesGcmSecretProtector Protector(string active, params (string Version, byte[] Key)[] keys) =>
        new(Options.Create(new SecretsOptions
        {
            KeyVersion = active,
            Keys = keys.ToDictionary(k => k.Version, k => Convert.ToBase64String(k.Key)),
        }));

    private static ProviderConnection Connection(ProviderCredentialVault vault, Guid tenantId, Guid id, IReadOnlyDictionary<string, string> secrets) =>
        new(id, tenantId, Guid.NewGuid(), "MOCK", "Feed", ProviderEnvironment.Sandbox, [], vault.Encrypt(tenantId, id, "MOCK", secrets),
            ProviderCredentialVault.Hints(secrets), DateTimeOffset.UtcNow);

    [Fact]
    public void Round_trips_and_is_bound_to_tenant_connection_and_provider()
    {
        var protector = Protector("v1", ("v1", RandomNumberGenerator.GetBytes(32)));
        var vault = new ProviderCredentialVault(protector);
        var secrets = new Dictionary<string, string> { ["apiKey"] = "mock_abcdefghijklmnop", ["apiSecret"] = "s3cret-value" };
        var tenantId = Guid.NewGuid();
        var c = Connection(vault, tenantId, Guid.NewGuid(), secrets);

        var config = vault.BuildConfig(c);
        Assert.Equal("mock_abcdefghijklmnop", config.Secrets.Get("apiKey"));
        Assert.DoesNotContain("s3cret", Encoding.UTF8.GetString(c.Credentials.Ciphertext), StringComparison.Ordinal);

        // The same ciphertext under another connection (or tenant) fails authentication.
        var moved = new ProviderConnection(Guid.NewGuid(), tenantId, Guid.NewGuid(), "MOCK", "Other", ProviderEnvironment.Sandbox, [], c.Credentials, [], DateTimeOffset.UtcNow);
        Assert.ThrowsAny<CryptographicException>(() => vault.Decrypt(moved));
        var otherTenant = new ProviderConnection(c.Id, Guid.NewGuid(), Guid.NewGuid(), "MOCK", "Other", ProviderEnvironment.Sandbox, [], c.Credentials, [], DateTimeOffset.UtcNow);
        Assert.ThrowsAny<CryptographicException>(() => vault.Decrypt(otherTenant));
    }

    [Fact]
    public void Rewrap_moves_credentials_to_the_active_key_version()
    {
        var k1 = RandomNumberGenerator.GetBytes(32);
        var k2 = RandomNumberGenerator.GetBytes(32);
        var oldVault = new ProviderCredentialVault(Protector("v1", ("v1", k1)));
        var c = Connection(oldVault, Guid.NewGuid(), Guid.NewGuid(), new Dictionary<string, string> { ["apiKey"] = "mock_key", ["apiSecret"] = "secret-value" });

        var rotated = new ProviderCredentialVault(Protector("v2", ("v1", k1), ("v2", k2)));
        Assert.True(rotated.NeedsRewrap(c));
        c.RewrapCredentials(rotated.Rewrap(c));
        Assert.Equal("v2", c.Credentials.KeyVersion);
        Assert.False(rotated.NeedsRewrap(c));

        // Once rewrapped, the old key can be removed.
        var v2Only = new ProviderCredentialVault(Protector("v2", ("v2", k2)));
        Assert.Equal("mock_key", v2Only.Decrypt(c).Get("apiKey"));
    }

    [Fact]
    public void Hints_show_only_the_last_four_characters_of_long_values()
    {
        var hints = ProviderCredentialVault.Hints(new Dictionary<string, string> { ["long"] = "abcdefghijklmnop1234", ["short"] = "abcdefghijklmno" });
        Assert.Equal("…1234", hints["long"]);
        Assert.Equal(string.Empty, hints["short"]);
    }

    [Fact]
    public void Decrypted_secrets_are_redacted_in_strings_and_json()
    {
        var secrets = new ProviderSecrets(new Dictionary<string, string> { ["apiKey"] = "mock_plaintext_value" });
        var config = new ProviderConnectionConfig(Guid.NewGuid(), Guid.NewGuid(), "MOCK", ProviderEnvironment.Sandbox, new Dictionary<string, string>(), secrets);
        Assert.DoesNotContain("plaintext", config.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("plaintext", JsonSerializer.Serialize(config), StringComparison.Ordinal);
        Assert.Contains("[redacted]", JsonSerializer.Serialize(config), StringComparison.Ordinal);
    }
}

public class ProviderRegistryTests
{
    [Fact]
    public void Lists_globaldatafeeds_as_unverified_with_its_documented_fields()
    {
        var options = Options.Create(new MarketDataOptions());
        var registry = new ProviderRegistry(
            [new MockMarketDataProvider(TimeProvider.System), new GlobalDataFeedsProvider(options, TimeProvider.System, NullLoggerFactory.Instance)], options);
        var gdf = registry.Find("globaldatafeeds");
        Assert.NotNull(gdf);
        Assert.Equal(ProviderAvailability.Unverified, gdf.Availability);
        Assert.Equal(["endpoint", "apiKey"], gdf.Fields.Select(f => f.Key));
        Assert.Equal(ProviderFieldKind.Secret, gdf.Fields.Single(f => f.Key == "apiKey").Kind);
        Assert.False(gdf.IsSynthetic);
        Assert.False(gdf.Capabilities.ProvidesSequenceNumbers);
        Assert.Equal(1, gdf.Capabilities.Limits.MaxSessionsPerConnection);
        Assert.True(gdf.TestOpensSession);
        Assert.NotNull(registry.GetAdapter(GlobalDataFeedsProvider.Code));
        Assert.NotNull(registry.GetAdapter("mock"));
    }

    [Fact]
    public void Globaldatafeeds_can_be_switched_off()
    {
        var options = Options.Create(new MarketDataOptions { GlobalDataFeeds = { Enabled = false } });
        var registry = new ProviderRegistry([new GlobalDataFeedsProvider(options, TimeProvider.System, NullLoggerFactory.Instance)], options);
        Assert.Null(registry.Find(GlobalDataFeedsProvider.Code));
        Assert.Null(registry.GetAdapter(GlobalDataFeedsProvider.Code));
    }

    [Fact]
    public void The_mock_provider_can_be_switched_off()
    {
        var registry = new ProviderRegistry([new MockMarketDataProvider(TimeProvider.System)], Options.Create(new MarketDataOptions { MockProviderEnabled = false }));
        Assert.Null(registry.Find(MockMarketDataProvider.Code));
        Assert.Null(registry.GetAdapter(MockMarketDataProvider.Code));
    }
}
