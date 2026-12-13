using TradeStation.Contracts.Licensing;
using TradeStation.Domain.Licensing;

namespace TradeStation.Application.Licensing;

public static class LicenceMapping
{
    public static LicenceDto ToDto(this Licence l, DateTimeOffset now) => new(
        l.Id,
        l.Plan?.Code ?? string.Empty,
        l.Plan?.Name ?? string.Empty,
        l.EvaluateStatus(now).ToString(),
        l.IsTrial,
        l.StartsAt,
        l.ExpiresAt,
        l.GraceUntil,
        l.MaxDevices,
        l.ActiveDeviceCount,
        l.KeyHint,
        l.StatusReason);

    public static DeviceDto ToDto(this LicenceActivation a) => new(a.Id, a.DeviceName, a.ActivatedAt, a.LastSeenAt, a.DeactivatedAt);
}
