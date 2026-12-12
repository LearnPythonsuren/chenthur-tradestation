using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradeStation.Contracts.Auth;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Licensing;
using TradeStation.Contracts.Tenancy;
using TradeStation.Domain.Identity;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Testing;

namespace TradeStation.SecurityTests;

public class AccessControlTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    /// <summary>Every endpoint reachable without a token. Adding one must be a deliberate, reviewed change.</summary>
    private static readonly string[] AnonymousAllowlist =
    [
        "GET /api/v1/licences/signing-keys",
        "GET /api/v1/system/info",
        "GET /health/live",
        "GET /health/ready",
        "POST /api/v1/auth/forgot-password",
        "POST /api/v1/auth/login",
        "POST /api/v1/auth/logout",
        "POST /api/v1/auth/mfa/verify",
        "POST /api/v1/auth/refresh",
        "POST /api/v1/auth/register",
        "POST /api/v1/auth/resend-verification",
        "POST /api/v1/auth/reset-password",
        "POST /api/v1/auth/verify-email",
        "POST /api/v1/licences/heartbeat",
    ];

    [Fact]
    public void Only_allowlisted_endpoints_allow_anonymous_access()
    {
        var anonymous = Routes.All(f).Where(r => r.AllowsAnonymous).Select(r => r.ToString()).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(AnonymousAllowlist.Order(StringComparer.Ordinal), anonymous);
    }

    [Fact]
    public async Task Every_other_endpoint_returns_401_without_a_token()
    {
        using var client = f.CreateApiClient();
        var protectedRoutes = Routes.All(f).Where(r => !r.AllowsAnonymous).ToList();
        Assert.True(protectedRoutes.Count > 25, "endpoint discovery failed");
        foreach (var route in protectedRoutes)
        {
            var res = await client.SendAsync(Routes.Request(route));
            Assert.True(res.StatusCode == HttpStatusCode.Unauthorized, $"{route} returned {(int)res.StatusCode}");
        }
    }

    [Fact]
    public async Task Admin_endpoints_are_forbidden_to_tenant_owners()
    {
        var user = await f.CreateUserAsync();
        var adminRoutes = Routes.All(f).Where(r => r.Pattern.StartsWith("/api/v1/admin", StringComparison.Ordinal)).ToList();
        Assert.True(adminRoutes.Count >= 10);
        foreach (var route in adminRoutes)
        {
            var res = await user.Client.SendAsync(Routes.Request(route));
            Assert.True(res.StatusCode == HttpStatusCode.Forbidden, $"{route} returned {(int)res.StatusCode}");
        }
    }

    [Fact]
    public async Task Platform_owner_without_mfa_in_the_session_is_forbidden()
    {
        var user = await f.CreateUserAsync(TestApi.NewEmail("nomfa"));
        await f.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            (await db.Users.SingleAsync(u => u.Id == user.Me.UserId)).SetPlatformRole(PlatformRole.PlatformOwner, f.Clock.GetUtcNow());
            return await db.SaveChangesAsync();
        });
        var client = await f.LoginWithPasswordAsync(user);
        Assert.Equal("PlatformOwner", (await client.GetFromJsonAsync<MeResponse>("/api/v1/auth/me"))!.PlatformRole);
        await (await client.GetAsync("/api/v1/admin/plans")).ExpectErrorAsync(HttpStatusCode.Forbidden, "FORBIDDEN");

        var (secret, _) = await f.EnrollMfaAsync(user with { Client = client });
        var withMfa = await f.LoginWithMfaAsync(user, secret);
        await (await withMfa.Client.GetAsync("/api/v1/admin/plans")).ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Registration_ignores_attempts_to_set_privileged_fields()
    {
        var email = TestApi.NewEmail("mass");
        using var client = f.CreateApiClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/register", new
        {
            email,
            password = TestApi.Password,
            displayName = "Mallory",
            platformRole = "PlatformOwner",
            tenantRole = "PlatformOwner",
            emailVerified = true,
        });
        await res.ExpectAsync(HttpStatusCode.Accepted);
        await (await client.PostLoginAsync(email, TestApi.Password)).ExpectErrorAsync(HttpStatusCode.Forbidden, "AUTH_EMAIL_NOT_VERIFIED");
        await f.VerifyAsync(email);
        var signedIn = await f.LoginWithPasswordAsync(new TestUser(email, TestApi.Password, client, null!, null!));
        var me = (await signedIn.GetFromJsonAsync<MeResponse>("/api/v1/auth/me"))!;
        Assert.Equal("None", me.PlatformRole);
        Assert.Equal("TenantOwner", me.TenantRole);
    }
}

/// <summary>Tenant A's resources must be invisible and immutable to tenant B, even with known identifiers.</summary>
public class TenantIsolationTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Another_tenant_cannot_deactivate_my_device()
    {
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        var act = await (await a.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("tenant-a-installation-1", "A desk")))
            .ReadAsync<ActivateDeviceResponse>(HttpStatusCode.OK);

        await (await b.Client.PostAsJsonAsync("/api/v1/licences/deactivate-device", new DeactivateDeviceRequest(act.Device.Id)))
            .ExpectErrorAsync(HttpStatusCode.NotFound, "LICENCE_DEVICE_NOT_FOUND");
        var devices = (await a.Client.GetFromJsonAsync<List<DeviceDto>>("/api/v1/licences/devices"))!;
        Assert.Null(Assert.Single(devices).DeactivatedAt);
    }

    [Fact]
    public async Task Another_tenant_cannot_activate_against_my_licence_key()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        var issued = await (await owner.Client.PostAsJsonAsync("/api/v1/admin/licences", new TradeStation.Contracts.Admin.IssueLicenceRequest(a.Me.TenantId, "ULTIMATE")))
            .ReadAsync<TradeStation.Contracts.Admin.IssueLicenceResponse>(HttpStatusCode.Created);

        var res = await b.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("tenant-b-installation-1", "B", issued.LicenceKey));
        await res.ExpectErrorAsync(HttpStatusCode.NotFound, "LICENCE_NOT_FOUND");
        Assert.Equal(0, (await owner.Client.GetFromJsonAsync<List<LicenceDto>>($"/api/v1/admin/tenants/{a.Me.TenantId}/licences"))!
            .Single(l => l.Id == issued.Licence.Id).ActiveDevices);
    }

    [Fact]
    public async Task Another_user_cannot_revoke_my_session()
    {
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        await (await b.Client.DeleteAsync($"/api/v1/auth/sessions/{a.Tokens.SessionId}")).ExpectErrorAsync(HttpStatusCode.NotFound, "SESSION_NOT_FOUND");
        using var client = f.CreateApiClient();
        await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(a.Tokens.RefreshToken))).ExpectAsync(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Tenant_reads_only_ever_return_the_callers_own_data()
    {
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        await a.Client.PatchAsJsonAsync("/api/v1/tenant", new UpdateTenantRequest("Tenant A secret name"));

        var bTenant = (await b.Client.GetFromJsonAsync<TenantDto>("/api/v1/tenant"))!;
        Assert.Equal(b.Me.TenantId, bTenant.Id);
        var members = (await b.Client.GetFromJsonAsync<List<MemberDto>>("/api/v1/tenant/members"))!;
        Assert.All(members, m => Assert.NotEqual(a.Email, m.Email));
        var licences = (await b.Client.GetFromJsonAsync<List<LicenceDto>>("/api/v1/licences"))!;
        Assert.Single(licences);

        var audit = (await b.Client.GetFromJsonAsync<PagedResult<AuditEventDto>>("/api/v1/tenant/audit-events?pageSize=100"))!;
        Assert.NotEmpty(audit.Items);
        Assert.All(audit.Items, e => Assert.Equal(b.Me.TenantId, e.TenantId));
        Assert.DoesNotContain(audit.Items, e => e.ActorUserId == a.Me.UserId);
    }

    [Fact]
    public async Task Licence_token_of_one_tenant_cannot_be_used_with_another_tenants_device()
    {
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        var actA = await (await a.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("shared-looking-fp-0001", "A")))
            .ReadAsync<ActivateDeviceResponse>(HttpStatusCode.OK);
        await (await b.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("other-installation-b1", "B"))).ExpectAsync(HttpStatusCode.OK);
        using var anon = f.CreateApiClient();
        await (await anon.PostAsJsonAsync("/api/v1/licences/heartbeat", new LicenceHeartbeatRequest(actA.LicenceToken, "other-installation-b1")))
            .ExpectErrorAsync(HttpStatusCode.Unauthorized, "LICENCE_TOKEN_INVALID");
    }
}
