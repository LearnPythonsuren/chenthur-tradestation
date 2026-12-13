using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TradeStation.Application.Abstractions;
using TradeStation.Contracts.Licensing;

namespace TradeStation.Infrastructure.Security;

/// <summary>
/// Signed licence claims for offline validation by local installations: a compact JWS (RFC 7515)
/// using ES256 (ECDSA P-256 / SHA-256). Only the platform holds the private key; installations
/// verify with the published public key (see <see cref="PublicKeys"/>), so a local copy cannot
/// mint or alter its own licence.
/// </summary>
public sealed class LicenceTokenService : ILicenceTokenService, IDisposable
{
    public const string TokenType = "licence+jwt";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ECDsa _signingKey;
    private readonly string _keyId;
    private readonly string _issuer;
    private readonly Dictionary<string, ECDsa> _verificationKeys = new(StringComparer.Ordinal);

    public LicenceTokenService(ECDsa signingKey, string keyId, string issuer, IReadOnlyDictionary<string, string>? previousPublicKeys = null)
    {
        if (signingKey.KeySize != 256)
        {
            throw new InvalidOperationException("The licence signing key must be an EC P-256 key.");
        }

        _signingKey = signingKey;
        _keyId = keyId;
        _issuer = issuer;
        _verificationKeys[keyId] = signingKey;
        foreach (var (kid, spki) in previousPublicKeys ?? new Dictionary<string, string>())
        {
            var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spki), out _);
            _verificationKeys[kid] = key;
        }

        PublicKeys = _verificationKeys.Select(kv => ToJwk(kv.Key, kv.Value)).ToList();
    }

    public IReadOnlyList<JsonWebKeyDto> PublicKeys { get; }

    public string Issue(LicenceTokenClaims claims)
    {
        var header = new Header("ES256", TokenType, _keyId);
        var payload = new Payload(
            _issuer,
            claims.LicenceId,
            claims.TenantId,
            claims.ActivationId,
            claims.DeviceFingerprintSha256,
            claims.PlanCode,
            claims.Status,
            claims.IsTrial,
            claims.Features,
            claims.Limits,
            claims.LicenceExpiresAt?.ToUnixTimeSeconds(),
            claims.GraceUntil?.ToUnixTimeSeconds(),
            claims.IssuedAt.ToUnixTimeSeconds(),
            claims.IssuedAt.ToUnixTimeSeconds(),
            claims.OfflineValidUntil.ToUnixTimeSeconds(),
            Guid.NewGuid().ToString("N"));
        var signingInput = $"{B64Url(JsonSerializer.SerializeToUtf8Bytes(header, Json))}.{B64Url(JsonSerializer.SerializeToUtf8Bytes(payload, Json))}";
        var signature = _signingKey.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"{signingInput}.{B64Url(signature)}";
    }

    public LicenceTokenClaims? Validate(string token, bool requireUnexpired, DateTimeOffset now)
    {
        try
        {
            var parts = token.Split('.');
            if (parts.Length != 3)
            {
                return null;
            }

            var header = JsonSerializer.Deserialize<Header>(FromB64Url(parts[0]), Json);
            if (header is null || header.Alg != "ES256" || header.Typ != TokenType || header.Kid is null
                || !_verificationKeys.TryGetValue(header.Kid, out var key))
            {
                return null;
            }

            var signature = FromB64Url(parts[2]);
            if (!key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            {
                return null;
            }

            var p = JsonSerializer.Deserialize<Payload>(FromB64Url(parts[1]), Json);
            if (p is null || p.Iss != _issuer)
            {
                return null;
            }

            var skew = TimeSpan.FromMinutes(2);
            if (DateTimeOffset.FromUnixTimeSeconds(p.Nbf) > now + skew)
            {
                return null;
            }

            var exp = DateTimeOffset.FromUnixTimeSeconds(p.Exp);
            if (requireUnexpired && exp <= now - skew)
            {
                return null;
            }

            return new LicenceTokenClaims(
                p.Sub, p.Tid, p.Aid, p.Dfp, p.Plan, p.St, p.Trial, p.Features ?? [], p.Limits ?? new Dictionary<string, long>(),
                p.Lexp is { } le ? DateTimeOffset.FromUnixTimeSeconds(le) : null,
                p.Lgrace is { } lg ? DateTimeOffset.FromUnixTimeSeconds(lg) : null,
                DateTimeOffset.FromUnixTimeSeconds(p.Iat),
                exp);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        foreach (var key in _verificationKeys.Values.Distinct())
        {
            key.Dispose();
        }
    }

    private static JsonWebKeyDto ToJwk(string kid, ECDsa key)
    {
        var p = key.ExportParameters(includePrivateParameters: false);
        return new JsonWebKeyDto("EC", "P-256", B64Url(p.Q.X!), B64Url(p.Q.Y!), kid, "sig", "ES256");
    }

    private static string B64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromB64Url(string s)
    {
        var b = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(b.PadRight(b.Length + ((4 - (b.Length % 4)) % 4), '='));
    }

    private sealed record Header(string Alg, string Typ, string? Kid);

    private sealed record Payload(
        string Iss,
        Guid Sub,
        Guid Tid,
        Guid Aid,
        string Dfp,
        string Plan,
        string St,
        bool Trial,
        IReadOnlyList<string>? Features,
        IReadOnlyDictionary<string, long>? Limits,
        long? Lexp,
        long? Lgrace,
        long Iat,
        long Nbf,
        long Exp,
        string Jti);
}
