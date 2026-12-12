using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace TradeStation.Application.Security;

/// <summary>Time-based one-time passwords (RFC 6238 over RFC 4226 HOTP, HMAC-SHA1, 30-second steps).</summary>
public static class Totp
{
    public const int PeriodSeconds = 30;
    public const int DefaultDigits = 6;

    public static long GetStep(DateTimeOffset time) => time.ToUnixTimeSeconds() / PeriodSeconds;

    public static string Compute(byte[] secret, long step, int digits = DefaultDigits)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[20];
#pragma warning disable CA5350 // HMAC-SHA1 is what RFC 6238 and authenticator apps use; it is not used for collision resistance.
        HMACSHA1.HashData(secret, counter, hash);
#pragma warning restore CA5350
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
                     | (hash[offset + 1] << 16)
                     | (hash[offset + 2] << 8)
                     | hash[offset + 3];
        var mod = (int)Math.Pow(10, digits);
        return (binary % mod).ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }

    /// <summary>
    /// Checks <paramref name="code"/> against steps within ±<paramref name="window"/> of now.
    /// Returns the matching step (for replay protection) or null. Comparison is constant-time.
    /// </summary>
    public static long? Verify(byte[] secret, string? code, DateTimeOffset now, int window = 1, int digits = DefaultDigits)
    {
        if (code is null)
        {
            return null;
        }

        var normalized = code.Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
        if (normalized.Length != digits || !normalized.All(char.IsAsciiDigit))
        {
            return null;
        }

        var current = GetStep(now);
        long? matched = null;
        var codeBytes = Encoding.ASCII.GetBytes(normalized);
        for (var i = -window; i <= window; i++)
        {
            var candidate = Encoding.ASCII.GetBytes(Compute(secret, current + i, digits));
            if (CryptographicOperations.FixedTimeEquals(candidate, codeBytes))
            {
                matched ??= current + i;
            }
        }

        return matched;
    }

    public static string BuildOtpAuthUri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}" +
        $"?secret={Base32.Encode(secret)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={DefaultDigits}&period={PeriodSeconds}";
}
