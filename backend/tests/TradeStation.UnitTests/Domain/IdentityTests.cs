using TradeStation.Domain.Common;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Security;
using TradeStation.Domain.Tenancy;

namespace TradeStation.UnitTests.Domain;

public class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private static User NewUser() => new(Guid.NewGuid(), "  Asha@Example.COM ", "hash", "Asha", Now);

    [Fact]
    public void Email_is_normalised() => Assert.Equal("asha@example.com", NewUser().Email);

    [Fact]
    public void Locks_out_after_max_failed_attempts_and_unlocks_after_duration()
    {
        var u = NewUser();
        for (var i = 0; i < 4; i++)
        {
            Assert.False(u.RegisterFailedSignIn(Now, 5, TimeSpan.FromMinutes(15)));
        }

        Assert.True(u.RegisterFailedSignIn(Now, 5, TimeSpan.FromMinutes(15)));
        Assert.True(u.IsLockedOut(Now.AddMinutes(14)));
        Assert.False(u.IsLockedOut(Now.AddMinutes(15)));
    }

    [Fact]
    public void Successful_sign_in_resets_counter()
    {
        var u = NewUser();
        u.RegisterFailedSignIn(Now, 5, TimeSpan.FromMinutes(15));
        u.RegisterSuccessfulSignIn(Now);
        Assert.Equal(0, u.FailedLoginCount);
    }

    [Fact]
    public void Mfa_step_cannot_be_replayed()
    {
        var u = NewUser();
        u.BeginMfaEnrollment(new EncryptedValue([1], [2], [3], "v1"), Now);
        u.CompleteMfaEnrollment(100, Now);
        Assert.Throws<DomainException>(() => u.AcceptMfaStep(100, Now));
        Assert.Throws<DomainException>(() => u.AcceptMfaStep(99, Now));
        u.AcceptMfaStep(101, Now);
        Assert.Equal(101, u.MfaLastUsedStep);
    }

    [Fact]
    public void Cannot_start_enrolment_when_mfa_already_enabled()
    {
        var u = NewUser();
        u.BeginMfaEnrollment(new EncryptedValue([1], [2], [3], "v1"), Now);
        u.CompleteMfaEnrollment(1, Now);
        Assert.Throws<DomainException>(() => u.BeginMfaEnrollment(new EncryptedValue([1], [2], [3], "v1"), Now));
    }

    [Fact]
    public void Disabling_mfa_clears_secrets()
    {
        var u = NewUser();
        u.BeginMfaEnrollment(new EncryptedValue([1], [2], [3], "v1"), Now);
        u.CompleteMfaEnrollment(1, Now);
        u.DisableMfa(Now);
        Assert.False(u.MfaEnabled);
        Assert.Null(u.MfaSecret);
        Assert.Null(u.MfaLastUsedStep);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-at-sign")]
    public void Rejects_invalid_email(string email) => Assert.Throws<DomainException>(() => User.NormalizeEmail(email));
}

public class RefreshTokenTests
{
    [Fact]
    public void Rotation_revokes_current_and_links_successor_in_same_family()
    {
        var now = DateTimeOffset.UtcNow;
        var t = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "h1", "dev", "Desk", "UA", null, "pwd mfa", now, now, TimeSpan.FromDays(14));
        var next = t.Rotate(Guid.NewGuid(), "h2", null, now.AddMinutes(5), TimeSpan.FromDays(14));
        Assert.False(t.IsActive(now.AddMinutes(5)));
        Assert.True(t.WasRotated);
        Assert.Equal(next.Id, t.ReplacedByTokenId);
        Assert.Equal(t.FamilyId, next.FamilyId);
        Assert.Equal("pwd mfa", next.AuthMethods);
        Assert.Equal(t.SessionStartedAt, next.SessionStartedAt);
        Assert.True(next.IsActive(now.AddMinutes(5)));
    }

    [Fact]
    public void Expired_token_is_not_active()
    {
        var now = DateTimeOffset.UtcNow;
        var t = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "h", "d", null, null, null, "pwd", now, now, TimeSpan.FromDays(1));
        Assert.False(t.IsActive(now.AddDays(1)));
    }
}

public class TenantAndTimeZoneTests
{
    [Fact]
    public void Default_timezone_is_india_and_converts_to_ist()
    {
        Assert.Equal("Asia/Kolkata", TimeZones.IndiaStandardTime);
        var utc = new DateTimeOffset(2026, 12, 12, 3, 45, 0, TimeSpan.Zero); // NSE opens 09:15 IST
        var ist = TimeZones.ToZone(utc, TimeZones.IndiaStandardTime);
        Assert.Equal(new TimeSpan(5, 30, 0), ist.Offset);
        Assert.Equal(9, ist.Hour);
        Assert.Equal(15, ist.Minute);
    }

    [Theory]
    [InlineData("Asia/Kolkata", true)]
    [InlineData("America/New_York", true)]
    [InlineData("Europe/London", true)]
    [InlineData("Mars/Olympus", false)]
    [InlineData("", false)]
    public void Validates_iana_ids(string id, bool valid) => Assert.Equal(valid, TimeZones.IsValidIana(id));

    [Fact]
    public void Tenant_rejects_invalid_timezone()
    {
        var t = new Tenant(Guid.NewGuid(), "W", TenantType.Individual, DeploymentMode.Cloud, "Asia/Kolkata", DateTimeOffset.UtcNow);
        Assert.Throws<DomainException>(() => t.ChangeTimezone("Nowhere/City", DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Only_tenant_owner_may_manage_tenant() =>
        Assert.All(Enum.GetValues<TenantRole>(), r => Assert.Equal(r == TenantRole.TenantOwner, TenantPermissions.CanManageTenant(r)));
}
