using TradeStation.Domain.Common;
using TradeStation.Domain.Security;

namespace TradeStation.Domain.Identity;

public sealed class User
{
    private User()
    {
        Email = string.Empty;
        PasswordHash = string.Empty;
        DisplayName = string.Empty;
    }

    public User(Guid id, string email, string passwordHash, string displayName, DateTimeOffset now)
    {
        Id = id;
        Email = NormalizeEmail(email);
        PasswordHash = passwordHash;
        DisplayName = Guard.NotBlank(displayName, "Display name", 100);
        Status = UserStatus.Active;
        PlatformRole = PlatformRole.None;
        PasswordChangedAt = now;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    /// <summary>Lower-cased, trimmed e-mail. Unique.</summary>
    public string Email { get; private set; }

    public string PasswordHash { get; private set; }

    public string DisplayName { get; private set; }

    public DateTimeOffset? EmailVerifiedAt { get; private set; }

    public bool MfaEnabled { get; private set; }

    /// <summary>Encrypted TOTP shared secret. Never returned to clients after enrolment.</summary>
    public EncryptedValue? MfaSecret { get; private set; }

    public EncryptedValue? MfaPendingSecret { get; private set; }

    /// <summary>Last TOTP time-step accepted; codes at or before it are rejected (replay protection).</summary>
    public long? MfaLastUsedStep { get; private set; }

    public PlatformRole PlatformRole { get; private set; }

    public UserStatus Status { get; private set; }

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockoutUntil { get; private set; }

    public DateTimeOffset PasswordChangedAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency token (PostgreSQL xmin).</summary>
    public uint Version { get; private set; }

    public bool IsEmailVerified => EmailVerifiedAt.HasValue;

    public static string NormalizeEmail(string email)
    {
        var normalized = Guard.NotBlank(email, "Email", 254).ToLowerInvariant();
        if (!normalized.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainException("VALIDATION_EMAIL", "Email is not valid.");
        }

        return normalized;
    }

    public bool IsLockedOut(DateTimeOffset now) => LockoutUntil is { } until && until > now;

    /// <summary>Counts a failed sign-in. Returns true if this failure started a lockout.</summary>
    public bool RegisterFailedSignIn(DateTimeOffset now, int maxAttempts, TimeSpan lockoutDuration)
    {
        FailedLoginCount++;
        UpdatedAt = now;
        if (FailedLoginCount >= maxAttempts)
        {
            FailedLoginCount = 0;
            LockoutUntil = now + lockoutDuration;
            return true;
        }

        return false;
    }

    public void RegisterSuccessfulSignIn(DateTimeOffset now)
    {
        FailedLoginCount = 0;
        LockoutUntil = null;
        UpdatedAt = now;
    }

    public void MarkEmailVerified(DateTimeOffset now)
    {
        EmailVerifiedAt ??= now;
        UpdatedAt = now;
    }

    public void ChangePassword(string newPasswordHash, DateTimeOffset now)
    {
        PasswordHash = newPasswordHash;
        PasswordChangedAt = now;
        FailedLoginCount = 0;
        LockoutUntil = null;
        UpdatedAt = now;
    }

    /// <summary>Replaces the hash with a stronger one after a successful verification (parameter upgrade).</summary>
    public void UpgradePasswordHash(string newPasswordHash, DateTimeOffset now)
    {
        PasswordHash = newPasswordHash;
        UpdatedAt = now;
    }

    public void BeginMfaEnrollment(EncryptedValue pendingSecret, DateTimeOffset now)
    {
        if (MfaEnabled)
        {
            throw new DomainException("MFA_ALREADY_ENABLED", "Multi-factor authentication is already enabled.");
        }

        MfaPendingSecret = pendingSecret;
        UpdatedAt = now;
    }

    public void CompleteMfaEnrollment(long acceptedStep, DateTimeOffset now)
    {
        if (MfaPendingSecret is null)
        {
            throw new DomainException("MFA_NOT_ENROLLING", "There is no pending MFA enrolment.");
        }

        MfaSecret = MfaPendingSecret;
        MfaPendingSecret = null;
        MfaEnabled = true;
        MfaLastUsedStep = acceptedStep;
        UpdatedAt = now;
    }

    /// <summary>Re-encrypts the MFA secrets under another key version (key rotation). The secrets themselves do not change.</summary>
    public void RewrapMfaSecrets(Func<EncryptedValue, EncryptedValue> rewrap)
    {
        if (MfaSecret is not null)
        {
            MfaSecret = rewrap(MfaSecret);
        }

        if (MfaPendingSecret is not null)
        {
            MfaPendingSecret = rewrap(MfaPendingSecret);
        }
    }

    public void DisableMfa(DateTimeOffset now)
    {
        MfaEnabled = false;
        MfaSecret = null;
        MfaPendingSecret = null;
        MfaLastUsedStep = null;
        UpdatedAt = now;
    }

    /// <summary>Records an accepted TOTP step. Throws if the step was already used (replay).</summary>
    public void AcceptMfaStep(long step, DateTimeOffset now)
    {
        if (MfaLastUsedStep is { } last && step <= last)
        {
            throw new DomainException("MFA_CODE_REUSED", "This code has already been used.");
        }

        MfaLastUsedStep = step;
        UpdatedAt = now;
    }

    public void SetPlatformRole(PlatformRole role, DateTimeOffset now)
    {
        PlatformRole = role;
        UpdatedAt = now;
    }

    public void Rename(string displayName, DateTimeOffset now)
    {
        DisplayName = Guard.NotBlank(displayName, "Display name", 100);
        UpdatedAt = now;
    }

    public void Disable(DateTimeOffset now)
    {
        Status = UserStatus.Disabled;
        UpdatedAt = now;
    }
}
