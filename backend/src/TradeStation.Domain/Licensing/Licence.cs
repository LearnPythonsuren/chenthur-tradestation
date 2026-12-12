using TradeStation.Domain.Common;

namespace TradeStation.Domain.Licensing;

/// <summary>
/// A software licence held by a tenant. Status is a state machine:
/// <code>
///   Pending ──(start reached)──▶ Active ──(expiry)──▶ Grace ──(grace end)──▶ Expired
///      │                          │  ▲                  │
///      │                     Suspend Reinstate       Suspend
///      │                          ▼  │                  │
///      │                        Suspended ◀─────────────┘
///      └────────────── any non-revoked state ──Revoke──▶ Revoked (terminal)
///   Extend: Pending/Active/Grace/Expired ──▶ time-derived status with new dates
/// </code>
/// Time-derived transitions (Pending→Active→Grace→Expired) are computed from the clock by
/// <see cref="EvaluateStatus"/> and persisted by <see cref="RefreshStatus"/>.
/// </summary>
public sealed class Licence
{
    private readonly List<LicenceActivation> _activations = [];

    private Licence()
    {
        LicenceKeyHash = string.Empty;
        KeyHint = string.Empty;
    }

    public Licence(
        Guid id,
        Guid tenantId,
        Guid planId,
        string licenceKeyHash,
        string keyHint,
        bool isTrial,
        DateTimeOffset startsAt,
        DateTimeOffset? expiresAt,
        TimeSpan gracePeriod,
        int maxDevices,
        DateTimeOffset now)
    {
        if (expiresAt is { } e && e <= startsAt)
        {
            throw new DomainException("LICENCE_INVALID_DATES", "Expiry must be after the start date.");
        }

        if (maxDevices < 0)
        {
            throw new DomainException("VALIDATION_MAX_DEVICES", "Maximum devices cannot be negative.");
        }

        if (gracePeriod < TimeSpan.Zero)
        {
            throw new DomainException("VALIDATION_GRACE", "Grace period cannot be negative.");
        }

        Id = id;
        TenantId = tenantId;
        PlanId = planId;
        LicenceKeyHash = licenceKeyHash;
        KeyHint = keyHint;
        IsTrial = isTrial;
        StartsAt = startsAt;
        ExpiresAt = expiresAt;
        GraceUntil = expiresAt + gracePeriod;
        MaxDevices = maxDevices;
        CreatedAt = now;
        UpdatedAt = now;
        Status = LicenceStatus.Pending;
        Status = EvaluateStatus(now);
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public Guid PlanId { get; private set; }

    public Plan? Plan { get; private set; }

    /// <summary>SHA-256 of the licence key. The key itself is shown once at issue and never stored.</summary>
    public string LicenceKeyHash { get; private set; }

    /// <summary>Last group of the key, so a user can tell keys apart.</summary>
    public string KeyHint { get; private set; }

    public LicenceStatus Status { get; private set; }

    public bool IsTrial { get; private set; }

    public DateTimeOffset StartsAt { get; private set; }

    /// <summary>Null for lifetime licences.</summary>
    public DateTimeOffset? ExpiresAt { get; private set; }

    public DateTimeOffset? GraceUntil { get; private set; }

    public int MaxDevices { get; private set; }

    public string? StatusReason { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public uint Version { get; private set; }

    public IReadOnlyCollection<LicenceActivation> Activations => _activations;

    public int ActiveDeviceCount => _activations.Count(a => a.IsActive);

    /// <summary>Pure: the status this licence has at <paramref name="now"/>.</summary>
    public LicenceStatus EvaluateStatus(DateTimeOffset now)
    {
        if (Status is LicenceStatus.Revoked or LicenceStatus.Suspended)
        {
            return Status;
        }

        if (now < StartsAt)
        {
            return LicenceStatus.Pending;
        }

        if (ExpiresAt is null || now < ExpiresAt)
        {
            return LicenceStatus.Active;
        }

        if (GraceUntil is { } grace && now < grace)
        {
            return LicenceStatus.Grace;
        }

        return LicenceStatus.Expired;
    }

    /// <summary>Persists any time-derived transition. Returns the previous status if it changed.</summary>
    public LicenceStatus? RefreshStatus(DateTimeOffset now)
    {
        var next = EvaluateStatus(now);
        if (next == Status)
        {
            return null;
        }

        var previous = Status;
        Status = next;
        UpdatedAt = now;
        return previous;
    }

    /// <summary>True when the licence currently grants software features (Active or Grace).</summary>
    public bool GrantsAccess(DateTimeOffset now) => EvaluateStatus(now) is LicenceStatus.Active or LicenceStatus.Grace;

    public void Suspend(string reason, DateTimeOffset now)
    {
        var current = EvaluateStatus(now);
        if (current is LicenceStatus.Revoked or LicenceStatus.Suspended)
        {
            throw InvalidTransition(current, LicenceStatus.Suspended);
        }

        Status = LicenceStatus.Suspended;
        StatusReason = Guard.NotBlank(reason, "Reason", 500);
        UpdatedAt = now;
    }

    public void Reinstate(DateTimeOffset now)
    {
        if (Status != LicenceStatus.Suspended)
        {
            throw InvalidTransition(Status, LicenceStatus.Active);
        }

        Status = LicenceStatus.Pending; // re-derive from dates
        Status = EvaluateStatus(now);
        StatusReason = null;
        UpdatedAt = now;
    }

    public void Revoke(string reason, DateTimeOffset now)
    {
        if (Status == LicenceStatus.Revoked)
        {
            throw InvalidTransition(Status, LicenceStatus.Revoked);
        }

        Status = LicenceStatus.Revoked;
        StatusReason = Guard.NotBlank(reason, "Reason", 500);
        foreach (var a in _activations.Where(a => a.IsActive))
        {
            a.Deactivate(now);
        }

        UpdatedAt = now;
    }

    public void Extend(DateTimeOffset? newExpiresAt, TimeSpan gracePeriod, DateTimeOffset now)
    {
        if (Status is LicenceStatus.Revoked or LicenceStatus.Suspended)
        {
            throw InvalidTransition(Status, LicenceStatus.Active);
        }

        if (newExpiresAt is { } e && (e <= StartsAt || e <= now))
        {
            throw new DomainException("LICENCE_INVALID_DATES", "New expiry must be in the future and after the start date.");
        }

        if (gracePeriod < TimeSpan.Zero)
        {
            throw new DomainException("VALIDATION_GRACE", "Grace period cannot be negative.");
        }

        ExpiresAt = newExpiresAt;
        GraceUntil = newExpiresAt + gracePeriod;
        Status = EvaluateStatus(now);
        UpdatedAt = now;
    }

    /// <summary>
    /// Activates a device (installation) against this licence. Idempotent for an already-active
    /// fingerprint. Enforces the device limit.
    /// </summary>
    public LicenceActivation ActivateDevice(Guid activationId, string fingerprintHash, string deviceName, DateTimeOffset now)
    {
        var status = EvaluateStatus(now);
        if (status is not (LicenceStatus.Active or LicenceStatus.Grace))
        {
            throw new DomainException("LICENCE_NOT_ACTIVE", $"The licence is {status} and cannot activate devices.");
        }

        var existing = _activations.FirstOrDefault(a => a.IsActive && a.DeviceFingerprintHash == fingerprintHash);
        if (existing is not null)
        {
            existing.Touch(deviceName, now);
            UpdatedAt = now;
            return existing;
        }

        if (ActiveDeviceCount >= MaxDevices)
        {
            throw new DomainException(
                "LICENCE_DEVICE_LIMIT",
                $"This licence allows {MaxDevices} device(s). Deactivate a device before adding another.");
        }

        var activation = new LicenceActivation(activationId, Id, fingerprintHash, deviceName, now);
        _activations.Add(activation);
        UpdatedAt = now; // touching the row makes concurrent activations conflict (optimistic concurrency)
        return activation;
    }

    public void DeactivateDevice(Guid activationId, DateTimeOffset now)
    {
        var activation = _activations.FirstOrDefault(a => a.Id == activationId && a.IsActive)
            ?? throw new DomainException("LICENCE_DEVICE_NOT_FOUND", "Device activation not found.");
        activation.Deactivate(now);
        UpdatedAt = now;
    }

    private static DomainException InvalidTransition(LicenceStatus from, LicenceStatus to) =>
        new("LICENCE_INVALID_TRANSITION", $"A licence cannot move from {from} to {to}.");
}
