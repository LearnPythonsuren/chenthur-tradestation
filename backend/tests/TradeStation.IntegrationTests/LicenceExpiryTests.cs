using System.Net;
using System.Net.Http.Json;
using TradeStation.Contracts.Admin;
using TradeStation.Contracts.Auth;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Licensing;
using TradeStation.Contracts.Tenancy;
using TradeStation.Testing;

namespace TradeStation.IntegrationTests;

/// <summary>Moves the clock by weeks, so it gets its own host and database.</summary>
public class LicenceExpiryTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Paid_licence_moves_active_to_grace_to_expired_and_access_follows()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var user = await f.CreateUserAsync();
        var now = f.Clock.GetUtcNow();
        var issued = await (await owner.Client.PostAsJsonAsync("/api/v1/admin/licences",
                new IssueLicenceRequest(user.Me.TenantId, "PROFESSIONAL", now, now.AddDays(30), GraceDays: 7)))
            .ReadAsync<IssueLicenceResponse>(HttpStatusCode.Created);
        Assert.Equal(now.AddDays(37), issued.Licence.GraceUntil);

        // Advance the clock, sign in again (access tokens last 10 minutes) and read the tenant's own view.
        async Task<(EntitlementsDto Features, HttpClient Client)> After(TimeSpan advance)
        {
            f.Clock.Advance(advance);
            var client = f.CreateApiClient();
            var tokens = (await (await client.PostLoginAsync(user.Email, user.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK)).Tokens!;
            client.UseBearer(tokens.AccessToken);
            return ((await client.GetFromJsonAsync<EntitlementsDto>("/api/v1/licences/features"))!, client);
        }

        var (grace, graceClient) = await After(TimeSpan.FromDays(31));
        Assert.Equal("Grace", grace.LicenceStatus);
        Assert.True(grace.Features["audit.view"]); // grace keeps access while payment is sorted out
        await (await graceClient.GetAsync("/api/v1/tenant/audit-events")).ExpectAsync(HttpStatusCode.OK);

        var (expired, expiredClient) = await After(TimeSpan.FromDays(7));
        Assert.Equal("Expired", expired.LicenceStatus); // the 14-day trial ended long ago as well
        Assert.DoesNotContain(expired.Features, kv => kv.Value);
        await (await expiredClient.GetAsync("/api/v1/tenant/audit-events")).ExpectErrorAsync(HttpStatusCode.Forbidden, "FEATURE_NOT_ENTITLED");
        await (await expiredClient.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("fp-expired-installation", "D")))
            .ExpectErrorAsync(HttpStatusCode.Forbidden, "LICENCE_NOT_ACTIVE");

        owner = await f.LoginWithMfaAsync(owner, owner.MfaSecret!);
        var audit = (await owner.Client.GetFromJsonAsync<PagedResult<AuditEventDto>>(
            $"/api/v1/admin/audit-events?tenantId={user.Me.TenantId}&action=licence.status_changed&pageSize=50"))!;
        Assert.NotEmpty(audit.Items);
    }
}
