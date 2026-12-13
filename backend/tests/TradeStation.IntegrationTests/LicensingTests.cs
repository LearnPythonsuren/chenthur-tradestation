using System.Net;
using System.Net.Http.Json;
using TradeStation.Contracts.Admin;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Licensing;
using TradeStation.Contracts.Tenancy;
using TradeStation.Testing;

namespace TradeStation.IntegrationTests;

public class LicensingTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task New_workspace_gets_a_14_day_professional_trial()
    {
        var user = await f.CreateUserAsync();
        var current = (await user.Client.GetFromJsonAsync<LicenceDto>("/api/v1/licences/current"))!;
        Assert.Equal("PROFESSIONAL", current.PlanCode);
        Assert.True(current.IsTrial);
        Assert.Equal("Active", current.Status);
        Assert.Equal(TimeSpan.FromDays(14), current.ExpiresAt - current.StartsAt);
        Assert.Equal(2, current.MaxDevices);

        var features = (await user.Client.GetFromJsonAsync<EntitlementsDto>("/api/v1/licences/features"))!;
        Assert.True(features.Features["audit.view"]);
        Assert.False(features.Features.GetValueOrDefault("trading.live"));
        Assert.Contains("broker", features.Notice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Device_activation_is_idempotent_and_enforces_the_plan_limit()
    {
        var user = await f.CreateUserAsync();
        var a = await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-desk-0001-installation", "Desk"))).ReadAsync<ActivateDeviceResponse>(HttpStatusCode.OK);
        var again = await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-desk-0001-installation", "Desk"))).ReadAsync<ActivateDeviceResponse>(HttpStatusCode.OK);
        Assert.Equal(a.Device.Id, again.Device.Id);
        await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-laptop-0002-installation", "Laptop"))).ExpectAsync(HttpStatusCode.OK);
        await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-third-0003-installation", "Third")))
            .ExpectErrorAsync(HttpStatusCode.Conflict, "LICENCE_DEVICE_LIMIT");

        await (await user.Client.PostAsJsonAsync("/api/v1/licences/deactivate-device", new DeactivateDeviceRequest(a.Device.Id))).ExpectAsync(HttpStatusCode.NoContent);
        await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-third-0003-installation", "Third"))).ExpectAsync(HttpStatusCode.OK);
        var devices = (await user.Client.GetFromJsonAsync<List<DeviceDto>>("/api/v1/licences/devices"))!;
        Assert.Equal(2, devices.Count(d => d.DeactivatedAt is null));
    }

    [Fact]
    public async Task Heartbeat_renews_the_offline_token_for_an_active_device_only()
    {
        var user = await f.CreateUserAsync();
        var act = await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-hb-000001-installation", "HB"))).ReadAsync<ActivateDeviceResponse>(HttpStatusCode.OK);
        Assert.True(act.OfflineValidUntil <= f.Clock.GetUtcNow().AddDays(7).AddSeconds(1));

        using var anonymous = f.CreateApiClient();
        f.Clock.Advance(TimeSpan.FromHours(1));
        var hb = await (await anonymous.PostAsJsonAsync("/api/v1/licences/heartbeat", new LicenceHeartbeatRequest(act.LicenceToken, "fp-hb-000001-installation")))
            .ReadAsync<LicenceHeartbeatResponse>(HttpStatusCode.OK);
        Assert.True(hb.OfflineValidUntil > act.OfflineValidUntil);
        Assert.Equal("Active", hb.Status);

        await (await anonymous.PostAsJsonAsync("/api/v1/licences/heartbeat", new LicenceHeartbeatRequest(act.LicenceToken, "another-device-fingerprint")))
            .ExpectErrorAsync(HttpStatusCode.Unauthorized, "LICENCE_TOKEN_INVALID");

        var again = await f.LoginWithPasswordAsync(user);
        await (await again.PostAsJsonAsync("/api/v1/licences/deactivate-device", new DeactivateDeviceRequest(act.Device.Id))).ExpectAsync(HttpStatusCode.NoContent);
        await (await anonymous.PostAsJsonAsync("/api/v1/licences/heartbeat", new LicenceHeartbeatRequest(hb.LicenceToken, "fp-hb-000001-installation")))
            .ExpectErrorAsync(HttpStatusCode.Forbidden, "LICENCE_DEVICE_DEACTIVATED");
    }

    [Fact]
    public async Task Signing_keys_are_published_as_es256_jwks()
    {
        using var client = f.CreateApiClient();
        var jwks = (await client.GetFromJsonAsync<JsonWebKeySetDto>("/api/v1/licences/signing-keys"))!;
        var key = Assert.Single(jwks.Keys);
        Assert.Equal(("EC", "P-256", "ES256", "sig"), (key.Kty, key.Crv, key.Alg, key.Use));
    }

    [Fact]
    public async Task Paid_licence_takes_precedence_and_plan_features_gate_endpoints()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var user = await f.CreateUserAsync();
        await (await user.Client.GetAsync("/api/v1/tenant/audit-events")).ExpectAsync(HttpStatusCode.OK);

        var issued = await (await owner.Client.PostAsJsonAsync("/api/v1/admin/licences", new IssueLicenceRequest(user.Me.TenantId, "STARTER")))
            .ReadAsync<IssueLicenceResponse>(HttpStatusCode.Created);
        Assert.StartsWith("CTS-", issued.LicenceKey, StringComparison.Ordinal);
        Assert.DoesNotContain(issued.LicenceKey, issued.Licence.KeyHint, StringComparison.Ordinal);

        var current = (await user.Client.GetFromJsonAsync<LicenceDto>("/api/v1/licences/current"))!;
        Assert.Equal("STARTER", current.PlanCode);
        Assert.False(current.IsTrial);
        // STARTER has no audit.view: the gate follows the current licence immediately.
        await (await user.Client.GetAsync("/api/v1/tenant/audit-events")).ExpectErrorAsync(HttpStatusCode.Forbidden, "FEATURE_NOT_ENTITLED");
    }

    [Fact]
    public async Task Admin_lifecycle_suspend_reinstate_extend_revoke()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var user = await f.CreateUserAsync();
        var issued = await (await owner.Client.PostAsJsonAsync("/api/v1/admin/licences", new IssueLicenceRequest(user.Me.TenantId, "ULTIMATE")))
            .ReadAsync<IssueLicenceResponse>(HttpStatusCode.Created);
        var id = issued.Licence.Id;
        await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-admin-0001-installation", "D1", issued.LicenceKey))).ExpectAsync(HttpStatusCode.OK);

        var suspended = await (await owner.Client.PostAsJsonAsync($"/api/v1/admin/licences/{id}/suspend", new LicenceReasonRequest("Payment overdue"))).ReadAsync<LicenceDto>(HttpStatusCode.OK);
        Assert.Equal("Suspended", suspended.Status);
        Assert.True((await user.Client.GetFromJsonAsync<LicenceDto>("/api/v1/licences/current"))!.IsTrial); // falls back to the trial

        Assert.Equal("Active", (await (await owner.Client.PostAsync($"/api/v1/admin/licences/{id}/reinstate", null)).ReadAsync<LicenceDto>(HttpStatusCode.OK)).Status);
        await (await owner.Client.PostAsync($"/api/v1/admin/licences/{id}/reinstate", null)).ExpectErrorAsync(HttpStatusCode.Conflict, "LICENCE_INVALID_TRANSITION");

        var newExpiry = issued.Licence.ExpiresAt!.Value.AddMonths(3);
        var extended = await (await owner.Client.PostAsJsonAsync($"/api/v1/admin/licences/{id}/extend", new ExtendLicenceRequest(newExpiry))).ReadAsync<LicenceDto>(HttpStatusCode.OK);
        Assert.Equal(newExpiry, extended.ExpiresAt);

        var revoked = await (await owner.Client.PostAsJsonAsync($"/api/v1/admin/licences/{id}/revoke", new LicenceReasonRequest("Chargeback"))).ReadAsync<LicenceDto>(HttpStatusCode.OK);
        Assert.Equal("Revoked", revoked.Status);
        Assert.Equal(0, revoked.ActiveDevices);

        var audit = (await owner.Client.GetFromJsonAsync<PagedResult<AuditEventDto>>($"/api/v1/admin/audit-events?tenantId={user.Me.TenantId}&pageSize=100"))!;
        foreach (var action in new[] { "licence.issued", "licence.suspended", "licence.reinstated", "licence.extended", "licence.revoked" })
        {
            Assert.Contains(audit.Items, e => e.Action == action && e.ActorUserId == owner.Me.UserId);
        }
    }

    [Fact]
    public async Task Admin_plans_are_configurable_and_validated()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var plans = (await owner.Client.GetFromJsonAsync<List<PlanDto>>("/api/v1/admin/plans"))!;
        Assert.Equal(2499m, plans.Single(p => p.Code == "PROFESSIONAL").Price);

        var request = new UpsertPlanRequest("TEAM" + Random.Shared.Next(1000, 9999), "Team", "Monthly", 7499.50m, "INR", 18m, false,
            new Dictionary<string, bool> { ["market.watch"] = true }, new Dictionary<string, long> { ["devices.max"] = 5 });
        var created = await (await owner.Client.PostAsJsonAsync("/api/v1/admin/plans", request)).ReadAsync<PlanDto>(HttpStatusCode.Created);
        Assert.Equal(7499.50m, created.Price);
        await (await owner.Client.PostAsJsonAsync("/api/v1/admin/plans", request)).ExpectErrorAsync(HttpStatusCode.Conflict, "PLAN_CODE_EXISTS");

        var bad = request with { Code = "BAD" + Random.Shared.Next(1000, 9999), Features = new Dictionary<string, bool> { ["free.lunch"] = true } };
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.PostAsJsonAsync("/api/v1/admin/plans", bad)).StatusCode);
    }
}
