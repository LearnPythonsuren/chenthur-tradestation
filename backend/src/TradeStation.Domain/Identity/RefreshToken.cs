namespace TradeStation.Domain.Identity;

/// <summary>
/// One link in a refresh-token chain. A chain ("family") is one signed-in session on one device.
/// Each use rotates the token; presenting an already-rotated token is treated as theft and revokes
/// the whole family. Only a SHA-256 hash of the token is stored.
/// </summary>
public sealed class RefreshToken
{
    public const string ReasonRotated = "rotated";
    public const string ReasonLogout = "logout";
    public const string ReasonReuseDetected = "reuse_detected";
    public const string ReasonSessionRevoked = "session_revoked";
    public const string ReasonPasswordChanged = "password_changed";
    public const string ReasonMfaChanged = "mfa_changed";

    private RefreshToken()
    {
        TokenHash = string.Empty;
        DeviceId = string.Empty;
        AuthMethods = string.Empty;
    }

    public RefreshToken(
        Guid id,
        Guid userId,
        Guid tenantId,
        Guid familyId,
        string tokenHash,
        string deviceId,
        string? deviceName,
        string? userAgent,
        string? ipHash,
        string authMethods,
        DateTimeOffset sessionStartedAt,
        DateTimeOffset now,
        TimeSpan lifetime)
    {
        Id = id;
        UserId = userId;
        TenantId = tenantId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        DeviceId = deviceId;
        DeviceName = deviceName;
        UserAgent = userAgent;
        IpHash = ipHash;
        AuthMethods = authMethods;
        SessionStartedAt = sessionStartedAt;
        CreatedAt = now;
        ExpiresAt = now + lifetime;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid TenantId { get; private set; }

    /// <summary>Session identifier shared by every token in a rotation chain.</summary>
    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; }

    public string DeviceId { get; private set; }

    public string? DeviceName { get; private set; }

    public string? UserAgent { get; private set; }

    public string? IpHash { get; private set; }

    /// <summary>Space-separated authentication methods (e.g. "pwd mfa") carried across rotations.</summary>
    public string AuthMethods { get; private set; }

    public DateTimeOffset SessionStartedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevokedReason { get; private set; }

    public Guid? ReplacedByTokenId { get; private set; }

    public uint Version { get; private set; }

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    /// <summary>True when this token was legitimately rotated; presenting it again means it leaked.</summary>
    public bool WasRotated => ReplacedByTokenId.HasValue;

    public RefreshToken Rotate(Guid newId, string newTokenHash, string? ipHash, DateTimeOffset now, TimeSpan lifetime)
    {
        var next = new RefreshToken(
            newId, UserId, TenantId, FamilyId, newTokenHash, DeviceId, DeviceName, UserAgent,
            ipHash ?? IpHash, AuthMethods, SessionStartedAt, now, lifetime);
        RevokedAt = now;
        RevokedReason = ReasonRotated;
        ReplacedByTokenId = newId;
        return next;
    }

    public void Revoke(DateTimeOffset now, string reason)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = now;
        RevokedReason = reason;
    }
}
