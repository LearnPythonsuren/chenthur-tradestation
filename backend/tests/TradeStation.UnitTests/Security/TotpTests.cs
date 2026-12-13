using System.Text;
using TradeStation.Application.Security;

namespace TradeStation.UnitTests.Security;

public class TotpTests
{
    private static readonly byte[] RfcSecret = Encoding.ASCII.GetBytes("12345678901234567890");

    // RFC 6238 Appendix B test vectors (HMAC-SHA1, 8 digits, 30-second steps).
    [Theory]
    [InlineData(59L, "94287082")]
    [InlineData(1111111109L, "07081804")]
    [InlineData(1111111111L, "14050471")]
    [InlineData(1234567890L, "89005924")]
    [InlineData(2000000000L, "69279037")]
    [InlineData(20000000000L, "65353130")]
    public void Matches_rfc6238_vectors(long unixSeconds, string expected)
    {
        var step = Totp.GetStep(DateTimeOffset.FromUnixTimeSeconds(unixSeconds));
        Assert.Equal(expected, Totp.Compute(RfcSecret, step, digits: 8));
    }

    [Fact]
    public void Verify_accepts_adjacent_step_and_returns_the_matched_step()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var previous = Totp.Compute(RfcSecret, Totp.GetStep(now) - 1);
        Assert.Equal(Totp.GetStep(now) - 1, Totp.Verify(RfcSecret, previous, now));
    }

    [Fact]
    public void Verify_rejects_codes_outside_the_window()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var old = Totp.Compute(RfcSecret, Totp.GetStep(now) - 3);
        Assert.Null(Totp.Verify(RfcSecret, old, now));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public void Verify_rejects_malformed_codes(string? code) =>
        Assert.Null(Totp.Verify(RfcSecret, code, DateTimeOffset.UtcNow));

    [Fact]
    public void Otpauth_uri_contains_issuer_account_and_base32_secret()
    {
        var uri = Totp.BuildOtpAuthUri("Chenthur TradeStation", "a@b.com", RfcSecret);
        Assert.StartsWith("otpauth://totp/Chenthur%20TradeStation:a%40b.com?secret=GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", uri);
        Assert.Contains("issuer=Chenthur%20TradeStation", uri);
    }
}

public class Base32Tests
{
    // RFC 4648 §10 test vectors (padding omitted).
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Encodes_and_decodes_rfc4648_vectors(string input, string expected)
    {
        Assert.Equal(expected, Base32.Encode(Encoding.ASCII.GetBytes(input)));
        Assert.Equal(input, Encoding.ASCII.GetString(Base32.Decode(expected)));
    }

    [Fact]
    public void Decode_rejects_invalid_characters() => Assert.Throws<FormatException>(() => Base32.Decode("MZ1!"));
}

public class SecureTokensTests
{
    [Fact]
    public void Licence_keys_have_expected_shape_and_are_unique()
    {
        var keys = Enumerable.Range(0, 200).Select(_ => SecureTokens.NewLicenceKey()).ToList();
        Assert.All(keys, k => Assert.Matches("^CTS(-[0-9A-HJKMNP-TV-Z]{5}){5}$", k));
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Licence_key_normalisation_ignores_case_and_whitespace() =>
        Assert.Equal("CTS-ABCDE-12345", SecureTokens.NormalizeLicenceKey(" cts-abcde -12345 "));

    [Fact]
    public void Url_tokens_are_url_safe_and_256_bit()
    {
        var t = SecureTokens.NewUrlToken();
        Assert.Equal(43, t.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", t);
    }
}

public class PasswordPolicyTests
{
    [Theory]
    [InlineData("short", false)]
    [InlineData("password1234", false)]
    [InlineData("aaaaaaaaaaaaaaaa", false)]
    [InlineData("ababababababab", false)]
    [InlineData("correct horse battery staple", true)]
    [InlineData("Tr4ding-Terminal-2026", true)]
    public void Validates_length_commonness_and_repetition(string password, bool valid) =>
        Assert.Equal(valid, PasswordPolicy.Validate(password, "someone@example.com").Count == 0);

    [Fact]
    public void Rejects_passwords_containing_the_email_local_part() =>
        Assert.NotEmpty(PasswordPolicy.Validate("my-ravikumar-password", "ravikumar@example.com"));

    [Fact]
    public void Rejects_passwords_longer_than_max() =>
        Assert.NotEmpty(PasswordPolicy.Validate(new string('x', 64) + new string('y', 65), null));
}
