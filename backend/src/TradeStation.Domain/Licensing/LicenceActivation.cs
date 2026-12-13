using TradeStation.Domain.Common;

namespace TradeStation.Domain.Licensing;

/// <summary>A device (installation) activated against a licence. The fingerprint is stored only as a keyed hash.</summary>
public sealed class LicenceActivation
{
    private LicenceActivation()
    {
        DeviceFingerprintHash = string.Empty;
        DeviceName = string.Empty;
    }

    internal LicenceActivation(Guid id, Guid licenceId, string fingerprintHash, string deviceName, DateTimeOffset now)
    {
        Id = id;
        LicenceId = licenceId;
        DeviceFingerprintHash = fingerprintHash;
        DeviceName = Guard.NotBlank(deviceName, "Device name", 100);
        ActivatedAt = now;
        LastSeenAt = now;
    }

    public Guid Id { get; private set; }

    public Guid LicenceId { get; private set; }

    public string DeviceFingerprintHash { get; private set; }

    public string DeviceName { get; private set; }

    public DateTimeOffset ActivatedAt { get; private set; }

    public DateTimeOffset LastSeenAt { get; private set; }

    public DateTimeOffset? DeactivatedAt { get; private set; }

    public bool IsActive => DeactivatedAt is null;

    internal void Touch(string deviceName, DateTimeOffset now)
    {
        DeviceName = Guard.NotBlank(deviceName, "Device name", 100);
        LastSeenAt = now;
    }

    public void Seen(DateTimeOffset now) => LastSeenAt = now;

    internal void Deactivate(DateTimeOffset now) => DeactivatedAt ??= now;
}
