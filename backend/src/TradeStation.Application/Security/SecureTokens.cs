using System.Security.Cryptography;

namespace TradeStation.Application.Security;

/// <summary>Cryptographically secure random values.</summary>
public static class SecureTokens
{
    // Crockford Base32: no I, L, O, U, so keys are unambiguous when read aloud or typed.
    private const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>URL-safe random token (default 256 bits).</summary>
    public static string NewUrlToken(int bytes = 32) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Licence key, e.g. CTS-7K3QF-M9X2A-... (5 groups of 5 = 125 bits).</summary>
    public static string NewLicenceKey()
    {
        var groups = Enumerable.Range(0, 5).Select(_ => RandomString(Crockford, 5));
        return "CTS-" + string.Join('-', groups);
    }

    /// <summary>Uppercases and strips whitespace so keys typed with different spacing hash identically.</summary>
    public static string NormalizeLicenceKey(string key) =>
        new string(key.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();

    /// <summary>MFA recovery code, e.g. 4kq9x-7mz2d (50 bits).</summary>
    public static string NewRecoveryCode() =>
        RandomString(Crockford, 5).ToLowerInvariant() + "-" + RandomString(Crockford, 5).ToLowerInvariant();

    public static string NormalizeRecoveryCode(string code) =>
        new string(code.Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();

    public static byte[] NewTotpSecret() => RandomNumberGenerator.GetBytes(20);

    private static string RandomString(string alphabet, int length) =>
        string.Create(length, alphabet, static (span, abc) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = abc[RandomNumberGenerator.GetInt32(abc.Length)];
            }
        });
}
