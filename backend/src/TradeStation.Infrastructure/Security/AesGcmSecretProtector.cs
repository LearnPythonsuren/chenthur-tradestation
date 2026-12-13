using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Domain.Security;

namespace TradeStation.Infrastructure.Security;

/// <summary>
/// AES-256-GCM with a 96-bit random nonce and 128-bit tag. The associated data binds each ciphertext
/// to its owner and purpose. Keys come from <see cref="SecretsOptions"/> (outside the database) and are
/// selected by version, so the active key can rotate while older ciphertext remains readable.
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly Dictionary<string, byte[]> _keys;

    public AesGcmSecretProtector(IOptions<SecretsOptions> options)
    {
        var o = options.Value;
        _keys = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (version, b64) in o.Keys)
        {
            if (string.IsNullOrWhiteSpace(b64))
            {
                continue;
            }

            byte[] key;
            try
            {
                key = Convert.FromBase64String(b64);
            }
            catch (FormatException)
            {
                throw new InvalidOperationException($"Secrets:Keys:{version} is not valid base64.");
            }

            if (key.Length != 32)
            {
                throw new InvalidOperationException($"Secrets:Keys:{version} must be exactly 32 bytes (AES-256).");
            }

            _keys[version] = key;
        }

        if (!_keys.ContainsKey(o.KeyVersion))
        {
            throw new InvalidOperationException(
                $"The active secrets key version '{o.KeyVersion}' is not configured. Set Secrets__Keys__{o.KeyVersion}.");
        }

        ActiveKeyVersion = o.KeyVersion;
    }

    public string ActiveKeyVersion { get; }

    public EncryptedValue Protect(ReadOnlySpan<byte> plaintext, string associatedData)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(_keys[ActiveKeyVersion], TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, Encoding.UTF8.GetBytes(associatedData));
        return new EncryptedValue(ciphertext, nonce, tag, ActiveKeyVersion);
    }

    public byte[] Unprotect(EncryptedValue value, string associatedData)
    {
        if (!_keys.TryGetValue(value.KeyVersion, out var key))
        {
            throw new CryptographicException($"Encryption key version '{value.KeyVersion}' is not available.");
        }

        var plaintext = new byte[value.Ciphertext.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(value.Nonce, value.Ciphertext, value.Tag, plaintext, Encoding.UTF8.GetBytes(associatedData));
        return plaintext;
    }
}
