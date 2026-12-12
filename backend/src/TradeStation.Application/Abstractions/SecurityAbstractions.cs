using TradeStation.Domain.Identity;
using TradeStation.Domain.Security;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Abstractions;

public enum PasswordVerification
{
    Failed,
    Success,
    SuccessRehashNeeded,
}

public interface IPasswordHasher
{
    string Hash(string password);

    PasswordVerification Verify(string hash, string password);
}

/// <summary>Authenticated encryption for secrets at rest (AES-256-GCM, versioned keys held outside the DB).</summary>
public interface ISecretProtector
{
    string ActiveKeyVersion { get; }

    /// <param name="associatedData">Binds the ciphertext to its owner/purpose so it cannot be swapped between rows.</param>
    EncryptedValue Protect(ReadOnlySpan<byte> plaintext, string associatedData);

    byte[] Unprotect(EncryptedValue value, string associatedData);
}

public interface ISecureHasher
{
    /// <summary>SHA-256 hex digest; for high-entropy values (tokens, keys).</summary>
    string HashToken(string token);

    /// <summary>HMAC-SHA256 with a server-side pepper; for low-entropy identifiers (IP, device id, e-mail).</summary>
    string KeyedHash(string purpose, string value);
}

public sealed record AccessTokenClaims(
    Guid UserId,
    Guid TenantId,
    TenantRole TenantRole,
    PlatformRole PlatformRole,
    Guid SessionId,
    IReadOnlyList<string> AuthMethods);

public sealed record IssuedToken(string Token, DateTimeOffset ExpiresAt);

public sealed record MfaChallenge(Guid UserId, Guid TenantId, string DeviceId, string? DeviceName);

public interface ITokenIssuer
{
    IssuedToken IssueAccessToken(AccessTokenClaims claims);

    IssuedToken IssueMfaChallenge(MfaChallenge challenge);

    Task<MfaChallenge?> ValidateMfaChallengeAsync(string token);
}

public sealed record LicenceTokenClaims(
    Guid LicenceId,
    Guid TenantId,
    Guid ActivationId,
    string DeviceFingerprintSha256,
    string PlanCode,
    string Status,
    bool IsTrial,
    IReadOnlyList<string> Features,
    IReadOnlyDictionary<string, long> Limits,
    DateTimeOffset? LicenceExpiresAt,
    DateTimeOffset? GraceUntil,
    DateTimeOffset IssuedAt,
    DateTimeOffset OfflineValidUntil);

public interface ILicenceTokenService
{
    string Issue(LicenceTokenClaims claims);

    /// <summary>Verifies the signature. When <paramref name="requireUnexpired"/> is false an expired
    /// offline window is accepted (a device coming back online may renew).</summary>
    LicenceTokenClaims? Validate(string token, bool requireUnexpired, DateTimeOffset now);

    IReadOnlyList<Contracts.Licensing.JsonWebKeyDto> PublicKeys { get; }
}

public sealed record EmailMessage(string To, string Subject, string TextBody, string HtmlBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
