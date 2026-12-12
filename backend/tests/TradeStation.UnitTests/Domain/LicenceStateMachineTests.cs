using TradeStation.Domain.Common;
using TradeStation.Domain.Licensing;

namespace TradeStation.UnitTests.Domain;

public class LicenceStateMachineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static Licence NewLicence(DateTimeOffset? starts = null, DateTimeOffset? expires = null, int graceDays = 7, int maxDevices = 2) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "hash", "HINT1", false,
            starts ?? T0, expires ?? T0.AddDays(30), TimeSpan.FromDays(graceDays), maxDevices, T0);

    [Fact]
    public void Status_follows_time_pending_active_grace_expired()
    {
        var l = NewLicence(starts: T0.AddDays(1), expires: T0.AddDays(31));
        Assert.Equal(LicenceStatus.Pending, l.EvaluateStatus(T0));
        Assert.Equal(LicenceStatus.Active, l.EvaluateStatus(T0.AddDays(1)));
        Assert.Equal(LicenceStatus.Grace, l.EvaluateStatus(T0.AddDays(31)));
        Assert.Equal(LicenceStatus.Grace, l.EvaluateStatus(T0.AddDays(37).AddSeconds(-1)));
        Assert.Equal(LicenceStatus.Expired, l.EvaluateStatus(T0.AddDays(38)));
    }

    [Fact]
    public void Lifetime_licence_never_expires()
    {
        var l = new Licence(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "h", "H", false, T0, null, TimeSpan.FromDays(7), 1, T0);
        Assert.Equal(LicenceStatus.Active, l.EvaluateStatus(T0.AddYears(50)));
        Assert.Null(l.GraceUntil);
    }

    [Fact]
    public void Grants_access_only_when_active_or_in_grace()
    {
        var l = NewLicence();
        Assert.True(l.GrantsAccess(T0));
        Assert.True(l.GrantsAccess(T0.AddDays(32)));
        Assert.False(l.GrantsAccess(T0.AddDays(40)));
    }

    [Fact]
    public void RefreshStatus_persists_transition_and_reports_previous_status()
    {
        var l = NewLicence();
        Assert.Null(l.RefreshStatus(T0.AddDays(1)));
        Assert.Equal(LicenceStatus.Active, l.RefreshStatus(T0.AddDays(31)));
        Assert.Equal(LicenceStatus.Grace, l.Status);
    }

    [Fact]
    public void Suspend_and_reinstate_rederives_status_from_dates()
    {
        var l = NewLicence();
        l.Suspend("Payment overdue", T0.AddDays(1));
        Assert.Equal(LicenceStatus.Suspended, l.EvaluateStatus(T0.AddDays(100)));
        Assert.False(l.GrantsAccess(T0.AddDays(2)));
        l.Reinstate(T0.AddDays(32));
        Assert.Equal(LicenceStatus.Grace, l.Status);
        Assert.Null(l.StatusReason);
    }

    [Fact]
    public void Revoked_is_terminal()
    {
        var l = NewLicence();
        l.Revoke("Fraud", T0);
        Assert.Throws<DomainException>(() => l.Reinstate(T0));
        Assert.Throws<DomainException>(() => l.Suspend("x", T0));
        Assert.Throws<DomainException>(() => l.Extend(T0.AddYears(1), TimeSpan.Zero, T0));
        Assert.Throws<DomainException>(() => l.Revoke("again", T0));
        Assert.Equal(LicenceStatus.Revoked, l.EvaluateStatus(T0.AddDays(1)));
    }

    [Fact]
    public void Extend_revives_an_expired_licence()
    {
        var l = NewLicence();
        var later = T0.AddDays(60);
        l.RefreshStatus(later);
        Assert.Equal(LicenceStatus.Expired, l.Status);
        l.Extend(later.AddDays(30), TimeSpan.FromDays(7), later);
        Assert.Equal(LicenceStatus.Active, l.Status);
        Assert.Equal(later.AddDays(37), l.GraceUntil);
    }

    [Fact]
    public void Extend_rejects_past_expiry()
    {
        var l = NewLicence();
        var ex = Assert.Throws<DomainException>(() => l.Extend(T0.AddDays(-1), TimeSpan.Zero, T0));
        Assert.Equal("LICENCE_INVALID_DATES", ex.Code);
    }

    [Fact]
    public void Constructor_rejects_expiry_before_start() =>
        Assert.Throws<DomainException>(() => NewLicence(starts: T0, expires: T0));

    [Fact]
    public void Device_activation_enforces_limit_and_is_idempotent_per_fingerprint()
    {
        var l = NewLicence(maxDevices: 2);
        var a = l.ActivateDevice(Guid.NewGuid(), "fp1", "Desk", T0);
        var again = l.ActivateDevice(Guid.NewGuid(), "fp1", "Desk renamed", T0.AddHours(1));
        Assert.Same(a, again);
        Assert.Equal("Desk renamed", a.DeviceName);
        l.ActivateDevice(Guid.NewGuid(), "fp2", "Laptop", T0);
        var ex = Assert.Throws<DomainException>(() => l.ActivateDevice(Guid.NewGuid(), "fp3", "Third", T0));
        Assert.Equal("LICENCE_DEVICE_LIMIT", ex.Code);

        l.DeactivateDevice(a.Id, T0);
        Assert.Equal(1, l.ActiveDeviceCount);
        l.ActivateDevice(Guid.NewGuid(), "fp3", "Third", T0);
        Assert.Equal(2, l.ActiveDeviceCount);
    }

    [Fact]
    public void Devices_cannot_be_activated_unless_licence_grants_access()
    {
        var l = NewLicence();
        l.Suspend("x", T0);
        Assert.Equal("LICENCE_NOT_ACTIVE", Assert.Throws<DomainException>(() => l.ActivateDevice(Guid.NewGuid(), "fp", "D", T0)).Code);
        var expired = NewLicence();
        Assert.Equal("LICENCE_NOT_ACTIVE", Assert.Throws<DomainException>(() => expired.ActivateDevice(Guid.NewGuid(), "fp", "D", T0.AddDays(90))).Code);
    }

    [Fact]
    public void Revoking_deactivates_all_devices()
    {
        var l = NewLicence();
        l.ActivateDevice(Guid.NewGuid(), "fp1", "D1", T0);
        l.ActivateDevice(Guid.NewGuid(), "fp2", "D2", T0);
        l.Revoke("Chargeback", T0.AddDays(1));
        Assert.Equal(0, l.ActiveDeviceCount);
    }
}

public class PlanTests
{
    private static Plan NewPlan(decimal price = 999m, string currency = "INR", Dictionary<string, bool>? features = null, Dictionary<string, long>? limits = null) =>
        new(Guid.NewGuid(), "starter", "Starter", BillingPeriod.Monthly, price, currency, 18m, false,
            features ?? new() { [FeatureKeys.MarketWatch] = true }, limits ?? new() { [LimitKeys.MaxDevices] = 1 }, DateTimeOffset.UtcNow);

    [Fact]
    public void Code_is_normalised_and_price_kept_as_decimal()
    {
        var p = NewPlan(price: 2499.005m);
        Assert.Equal("STARTER", p.Code);
        Assert.Equal(2499.00m, p.Price); // banker's rounding to 2 dp
        Assert.True(p.HasFeature(FeatureKeys.MarketWatch));
        Assert.False(p.HasFeature(FeatureKeys.LiveTradingEligible));
        Assert.Equal(1, p.GetLimit(LimitKeys.MaxDevices));
    }

    [Fact]
    public void Rejects_unknown_features_and_limits_negative_price_and_bad_currency()
    {
        Assert.Throws<DomainException>(() => NewPlan(features: new() { ["free.money"] = true }));
        Assert.Throws<DomainException>(() => NewPlan(limits: new() { ["bogus"] = 1 }));
        Assert.Throws<DomainException>(() => NewPlan(limits: new() { [LimitKeys.MaxDevices] = -1 }));
        Assert.Throws<DomainException>(() => NewPlan(price: -1m));
        Assert.Throws<DomainException>(() => NewPlan(currency: "RUPEES"));
    }
}
