using System.Net;
using System.Net.Http.Json;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Tenancy;
using TradeStation.Testing;

namespace TradeStation.IntegrationTests;

public class TenantTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Owner_can_read_and_update_the_workspace_and_the_change_is_audited()
    {
        var user = await f.CreateUserAsync(tenantName: "Original");
        var tenant = (await user.Client.GetFromJsonAsync<TenantDto>("/api/v1/tenant"))!;
        Assert.Equal(user.Me.TenantId, tenant.Id);
        Assert.Equal("Asia/Kolkata", tenant.Timezone);

        var updated = await (await user.Client.PatchAsJsonAsync("/api/v1/tenant", new UpdateTenantRequest("Renamed", "Europe/London"))).ReadAsync<TenantDto>(HttpStatusCode.OK);
        Assert.Equal("Renamed", updated.Name);
        Assert.Equal("Europe/London", updated.Timezone);

        var audit = (await user.Client.GetFromJsonAsync<PagedResult<AuditEventDto>>("/api/v1/tenant/audit-events"))!;
        Assert.Contains(audit.Items, e => e.Action == "tenant.updated" && e.ActorUserId == user.Me.UserId);
        Assert.All(audit.Items, e => Assert.Equal(user.Me.TenantId, e.TenantId));
    }

    [Fact]
    public async Task Invalid_timezone_is_rejected()
    {
        var user = await f.CreateUserAsync();
        var res = await user.Client.PatchAsJsonAsync("/api/v1/tenant", new UpdateTenantRequest(null, "Not/AZone"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("Asia/Kolkata", (await user.Client.GetFromJsonAsync<TenantDto>("/api/v1/tenant"))!.Timezone);
    }

    [Fact]
    public async Task Members_list_contains_the_owner()
    {
        var user = await f.CreateUserAsync();
        var members = (await user.Client.GetFromJsonAsync<List<MemberDto>>("/api/v1/tenant/members"))!;
        var owner = Assert.Single(members);
        Assert.Equal(user.Email, owner.Email);
        Assert.Equal("TenantOwner", owner.Role);
    }

    [Fact]
    public async Task Audit_log_records_sign_in_events_in_utc()
    {
        var user = await f.CreateUserAsync();
        var audit = (await user.Client.GetFromJsonAsync<PagedResult<AuditEventDto>>("/api/v1/tenant/audit-events?pageSize=50"))!;
        Assert.Contains(audit.Items, e => e.Action == "auth.register");
        Assert.Contains(audit.Items, e => e.Action == "auth.login.succeeded");
        Assert.All(audit.Items, e => Assert.Equal(TimeSpan.Zero, e.CreatedAt.Offset));
        Assert.True(audit.Items.SequenceEqual(audit.Items.OrderByDescending(e => e.CreatedAt)));
    }
}
