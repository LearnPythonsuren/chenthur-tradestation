using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;

namespace TradeStation.Infrastructure.Security;

public sealed class SecureHasher : ISecureHasher
{
    private readonly byte[] _pepper;

    public SecureHasher(IOptions<HashingOptions> options)
    {
        try
        {
            _pepper = Convert.FromBase64String(options.Value.HashingPepper ?? string.Empty);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Security:HashingPepper must be base64.");
        }

        if (_pepper.Length < 32)
        {
            throw new InvalidOperationException("Security:HashingPepper must be at least 32 bytes (base64). Set Security__HashingPepper.");
        }
    }

    public string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public string KeyedHash(string purpose, string value) =>
        Convert.ToHexString(HMACSHA256.HashData(_pepper, Encoding.UTF8.GetBytes($"{purpose}:{value}"))).ToLowerInvariant();
}
