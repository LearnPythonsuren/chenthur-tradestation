namespace TradeStation.Infrastructure.Security;

public sealed class PasswordHashingOptions
{
    public const string Section = "PasswordHashing";

    // OWASP 2024 minimum for Argon2id: m=19 MiB, t=2, p=1.
    public int MemoryKiB { get; set; } = 19456;

    public int Iterations { get; set; } = 2;

    public int Parallelism { get; set; } = 1;
}

/// <summary>
/// Key ring for secrets at rest. Keys are base64 32-byte AES keys supplied from outside the database
/// (environment, secret manager, or OS key store). Old versions stay listed so existing ciphertext
/// can still be decrypted after rotation.
/// </summary>
public sealed class SecretsOptions
{
    public const string Section = "Secrets";

    /// <summary>Configuration (env/secret manager). WindowsDpapi is planned for local mode; see ADR-0003.</summary>
    public string KeyProvider { get; set; } = "Configuration";

    public string KeyVersion { get; set; } = "v1";

    public Dictionary<string, string> Keys { get; set; } = [];
}

public sealed class HashingOptions
{
    public const string Section = "Security";

    /// <summary>Base64, at least 32 bytes. Stable across key rotations (hashes are used for lookups).</summary>
    public string HashingPepper { get; set; } = string.Empty;
}

public sealed class JwtOptions
{
    public const string Section = "Jwt";

    public string Issuer { get; set; } = "chenthur-tradestation";

    public string Audience { get; set; } = "chenthur-tradestation-api";

    /// <summary>HMAC-SHA256 key; at least 32 bytes of random data.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public const string AccessTokenType = "at+jwt";
    public const string MfaChallengeType = "mfa-challenge+jwt";
}

public sealed class LicenceSigningOptions
{
    public const string Section = "LicenceSigning";

    public string Issuer { get; set; } = "chenthur-tradestation-licensing";

    /// <summary>Base64 PKCS#8 DER of an EC P-256 private key.</summary>
    public string PrivateKey { get; set; } = string.Empty;

    public string KeyId { get; set; } = "lic-1";

    /// <summary>Retired public keys (base64 SubjectPublicKeyInfo DER), kept so older tokens still verify after rotation.</summary>
    public Dictionary<string, string> PreviousPublicKeys { get; set; } = [];
}
