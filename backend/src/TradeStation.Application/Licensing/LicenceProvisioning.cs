using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Security;
using TradeStation.Domain.Licensing;

namespace TradeStation.Application.Licensing;

/// <summary>Creates licences and their one-time keys.</summary>
public sealed class LicenceProvisioning(IAppDbContext db, ISecureHasher hasher, IOptions<LicensingOptions> options)
{
    public async Task<Licence?> CreateTrialAsync(Guid tenantId, DateTimeOffset now, CancellationToken ct)
    {
        var code = options.Value.TrialPlanCode;
        if (string.IsNullOrWhiteSpace(code) || options.Value.TrialDays <= 0)
        {
            return null;
        }

        var plan = await db.Plans.SingleOrDefaultAsync(p => p.Code == Plan.NormalizeCode(code) && p.Active, ct);
        if (plan is null)
        {
            return null;
        }

        var (licence, _) = Create(tenantId, plan, now, now.AddDays(options.Value.TrialDays), TimeSpan.Zero, null, isTrial: true, now);
        return licence;
    }

    /// <summary>Returns the licence (already added to the unit of work) and the plaintext key, which must be shown once.</summary>
    public (Licence Licence, string Key) Create(
        Guid tenantId,
        Plan plan,
        DateTimeOffset startsAt,
        DateTimeOffset? expiresAt,
        TimeSpan grace,
        int? maxDevices,
        bool isTrial,
        DateTimeOffset now)
    {
        if (expiresAt is null && plan.BillingPeriod != BillingPeriod.Lifetime)
        {
            expiresAt = plan.BillingPeriod == BillingPeriod.Annual ? startsAt.AddYears(1) : startsAt.AddMonths(1);
        }

        var key = SecureTokens.NewLicenceKey();
        var devices = maxDevices ?? (int)Math.Min(plan.GetLimit(LimitKeys.MaxDevices) ?? 1, int.MaxValue);
        var licence = new Licence(
            Guid.NewGuid(),
            tenantId,
            plan.Id,
            hasher.HashToken(SecureTokens.NormalizeLicenceKey(key)),
            key[^5..],
            isTrial,
            startsAt,
            expiresAt,
            grace,
            devices,
            now);
        db.Licences.Add(licence);
        return (licence, key);
    }
}
