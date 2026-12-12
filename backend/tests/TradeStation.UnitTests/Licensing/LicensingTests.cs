using System.Security.Cryptography;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Licensing;
using TradeStation.Domain.Licensing;
using TradeStation.Infrastructure.Security;

namespace TradeStation.UnitTests.Licensing;

public class CurrentLicenceSelectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    private static Licence L(bool trial, DateTimeOffset? expires, DateTimeOffset? starts = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid().ToString(), "H", trial, starts ?? Now.AddDays(-1), expires, TimeSpan.Zero, 1, Now);

    [Fact]
    public void Prefers_access_granting_then_paid_then_latest_expiry()
    {
        var expiredPaid = L(false, Now.AddDays(-0.5), Now.AddDays(-30));
        var trial = L(true, Now.AddDays(10));
        var paidShort = L(false, Now.AddDays(5));
        var paidLong = L(false, Now.AddDays(300));
        Assert.Same(paidLong, CurrentLicenceSelector.Select([expiredPaid, trial, paidShort, paidLong], Now));
        Assert.Same(trial, CurrentLicenceSelector.Select([expiredPaid, trial], Now));
        Assert.Same(expiredPaid, CurrentLicenceSelector.Select([expiredPaid], Now));
        Assert.Null(CurrentLicenceSelector.Select([], Now));
    }

    [Fact]
    public void Suspended_paid_licence_falls_back_to_trial()
    {
        var paid = L(false, Now.AddDays(30));
        paid.Suspend("overdue", Now);
        var trial = L(true, Now.AddDays(5));
        Assert.Same(trial, CurrentLicenceSelector.Select([paid, trial], Now));
    }
}

public class LicenceTokenServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    private static LicenceTokenClaims Claims(DateTimeOffset? offlineUntil = null) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "abc123", "ULTIMATE", "Active", false,
        [FeatureKeys.MarketWatch, FeatureKeys.ChartsAdvanced], new Dictionary<string, long> { [LimitKeys.MaxDevices] = 3 },
        Now.AddDays(30), Now.AddDays(37), Now, offlineUntil ?? Now.AddDays(7));

    private static LicenceTokenService Service(ECDsa? key = null, string kid = "lic-1", Dictionary<string, string>? previous = null) =>
        new(key ?? ECDsa.Create(ECCurve.NamedCurves.nistP256), kid, "test-issuer", previous);

    [Fact]
    public void Round_trips_all_claims()
    {
        using var svc = Service();
        var claims = Claims();
        var token = svc.Issue(claims);
        Assert.Equal(3, token.Split('.').Length);
        var back = svc.Validate(token, requireUnexpired: true, Now.AddDays(1));
        Assert.NotNull(back);
        Assert.Equal(claims.LicenceId, back.LicenceId);
        Assert.Equal(claims.TenantId, back.TenantId);
        Assert.Equal(claims.Features, back.Features);
        Assert.Equal(3, back.Limits[LimitKeys.MaxDevices]);
        Assert.Equal(claims.OfflineValidUntil, back.OfflineValidUntil);
    }

    [Fact]
    public void Rejects_modified_payload()
    {
        using var svc = Service();
        var parts = svc.Issue(Claims()).Split('.');
        var payload = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parts[1].Replace('-', '+').Replace('_', '/').PadRight(parts[1].Length + ((4 - (parts[1].Length % 4)) % 4), '=')));
        var forged = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(payload.Replace("ULTIMATE", "UNLIMITD", StringComparison.Ordinal)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Null(svc.Validate($"{parts[0]}.{forged}.{parts[2]}", false, Now));
    }

    [Fact]
    public void Rejects_token_signed_by_another_key()
    {
        using var issuer = Service();
        using var verifier = Service();
        Assert.Null(verifier.Validate(issuer.Issue(Claims()), false, Now));
    }

    [Fact]
    public void Expiry_is_enforced_only_when_required()
    {
        using var svc = Service();
        var token = svc.Issue(Claims(offlineUntil: Now.AddDays(1)));
        Assert.Null(svc.Validate(token, requireUnexpired: true, Now.AddDays(2)));
        Assert.NotNull(svc.Validate(token, requireUnexpired: false, Now.AddDays(2)));
    }

    [Fact]
    public void Tokens_from_a_retired_key_still_verify_after_rotation()
    {
        using var oldKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var oldSvc = Service(ECDsa.Create(oldKey.ExportParameters(true)), "lic-1");
        var token = oldSvc.Issue(Claims());
        using var rotated = Service(kid: "lic-2", previous: new() { ["lic-1"] = Convert.ToBase64String(oldKey.ExportSubjectPublicKeyInfo()) });
        Assert.NotNull(rotated.Validate(token, false, Now));
        Assert.Equal(2, rotated.PublicKeys.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a.b")]
    [InlineData("not.a.token")]
    [InlineData("eyJhbGciOiJub25lIiwidHlwIjoibGljZW5jZStqd3QiLCJraWQiOiJsaWMtMSJ9.e30.")]
    public void Rejects_garbage_and_alg_none(string token)
    {
        using var svc = Service();
        Assert.Null(svc.Validate(token, false, Now));
    }
}
