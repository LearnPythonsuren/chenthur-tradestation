using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradeStation.Contracts.MarketData;
using TradeStation.Domain.Audit;
using TradeStation.Infrastructure.MarketData;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Testing;
using static TradeStation.Testing.ProviderTestKit;

namespace TradeStation.IntegrationTests;

public class ProviderConnectionTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task The_catalogue_lists_the_mock_provider_and_GlobalDataFeeds_as_unverified()
    {
        var user = await f.CreateUserAsync();
        var providers = await (await user.Client.GetAsync("/api/v1/providers")).ReadAsync<List<ProviderDto>>(HttpStatusCode.OK);

        var mock = Assert.Single(providers, p => p.Code == "MOCK");
        Assert.True(mock.Enabled);
        Assert.True(mock.Synthetic);
        Assert.Equal(["Sandbox"], mock.Environments);
        Assert.Contains(mock.Fields, x => x is { Key: "apiKey", Kind: "secret", Required: true });

        // Built from public documentation only: usable, but flagged so clients know it is not verified live.
        var gdf = Assert.Single(providers, p => p.Code == "GLOBALDATAFEEDS");
        Assert.True(gdf.Enabled);
        Assert.False(gdf.Synthetic);
        Assert.Equal("Unverified", gdf.Availability);
        Assert.Equal(["Live"], gdf.Environments);
        Assert.Contains(gdf.Fields, x => x is { Key: "endpoint", Kind: "text", Required: true });
        Assert.Contains(gdf.Fields, x => x is { Key: "apiKey", Kind: "secret", Required: true });
        Assert.Contains("not yet tested", gdf.AvailabilityNote, StringComparison.OrdinalIgnoreCase);

        var caps = await (await user.Client.GetAsync("/api/v1/providers/mock/capabilities")).ReadAsync<ProviderCapabilitiesDto>(HttpStatusCode.OK);
        Assert.Contains(caps.Exchanges.Single().Segments, s => s.Code == "FO");
        await (await user.Client.GetAsync("/api/v1/providers/nope/capabilities")).ExpectErrorAsync(HttpStatusCode.NotFound, "PROVIDER_NOT_FOUND");
    }

    [Fact]
    public async Task Full_lifecycle_add_test_connect_stream_disconnect_delete()
    {
        var user = await f.CreateUserAsync();
        var created = await user.CreateMockAsync(apiKey: "mock_lifecycle_key_0001", name: "Primary feed");
        Assert.Equal("Untested", created.Status);
        Assert.Equal("client-7", created.Settings["clientId"]);
        Assert.Equal("…0001", created.CredentialHints["apiKey"]);
        Assert.Equal("…-123", created.CredentialHints["apiSecret"]); // 16+ characters: last four only

        var test = await user.TestConnectionAsync(created.Id);
        Assert.True(test.Succeeded);
        Assert.Equal("Verified", test.Connection.Status);
        Assert.True(test.EntitlementCount > 10);
        Assert.Equal(299, test.RateLimit!.Remaining);

        var entitlements = await (await user.Client.GetAsync($"{Base}/{created.Id}/entitlements")).ReadAsync<List<ProviderEntitlementDto>>(HttpStatusCode.OK);
        Assert.Equal(test.EntitlementCount, entitlements.Count);
        Assert.All(entitlements, e => Assert.True(e.Effective));
        Assert.Contains(entitlements, e => e is { ExchangeCode: "MOCK", SegmentCode: "FO", DataType: "OptionChain", Source: "ProviderReported" });

        var connecting = await user.ConnectAsync(created.Id);
        Assert.Equal("Connecting", connecting.Status);
        Assert.True((await user.HealthAsync(created.Id)).WaitingForWorker);

        var supervisor = f.NewSupervisor("worker-lifecycle");
        try
        {
            var connected = await f.DriveUntilAsync(user, created.Id, supervisor, h => h.Status == "Connected", "connected");
            Assert.False(connected.WaitingForWorker);
            Assert.NotNull(connected.LastConnectedAt);
            Assert.NotNull(connected.AccountCapabilities);

            var streaming = await f.DriveUntilAsync(user, created.Id, supervisor, h => h.EventsReceived >= 2, "events", advanceClock: true);
            Assert.False(streaming.Stale);
            Assert.NotNull(streaming.LastEventAt);
            Assert.NotNull(streaming.RateLimit);

            var disconnecting = await user.DisconnectAsync(created.Id);
            Assert.Equal("Disconnecting", disconnecting.Status);
            await f.DriveUntilAsync(user, created.Id, supervisor, h => h.Status == "Disconnected", "disconnected");
            Assert.False(supervisor.IsRunning(created.Id));
        }
        finally
        {
            await supervisor.ShutDownAsync(user, created.Id);
        }

        var delete = await user.Client.DeleteAsync($"{Base}/{created.Id}");
        await delete.ExpectAsync(HttpStatusCode.NoContent);
        await (await user.Client.GetAsync($"{Base}/{created.Id}")).ExpectErrorAsync(HttpStatusCode.NotFound, "CONNECTION_NOT_FOUND");

        // Audit times come from the fake clock, so several events share a timestamp: compare the set, not the order.
        var actions = await f.WithScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().AuditEvents.IgnoreQueryFilters()
            .Where(e => e.ResourceId == created.Id.ToString()).Select(e => e.Action).ToListAsync());
        Assert.Equal(
            new[]
            {
                AuditActions.ProviderConnectionCreated, AuditActions.ProviderConnectionTested, AuditActions.ProviderConnectionConnectRequested,
                AuditActions.ProviderSessionOpened, AuditActions.ProviderConnectionDisconnectRequested, AuditActions.ProviderSessionClosed,
                AuditActions.ProviderConnectionDeleted,
            }.Order(StringComparer.Ordinal),
            actions.Order(StringComparer.Ordinal));
        var entitlementRows = await f.WithScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().ProviderEntitlements.IgnoreQueryFilters()
            .CountAsync(e => e.ProviderConnectionId == created.Id));
        Assert.Equal(0, entitlementRows);
    }

    [Fact]
    public async Task Connecting_requires_a_successful_test()
    {
        var user = await f.CreateUserAsync();
        var c = await user.CreateMockAsync();
        await (await user.Client.PostAsync($"{Base}/{c.Id}/connect", null)).ExpectErrorAsync(HttpStatusCode.Conflict, "CONNECTION_NOT_VERIFIED");

        var bad = await user.CreateMockAsync(apiKey: "mock_bad_key");
        var test = await user.TestConnectionAsync(bad.Id);
        Assert.False(test.Succeeded);
        Assert.Equal("PROVIDER_AUTH_FAILED", test.ErrorCode);
        Assert.Equal("TestFailed", test.Connection.Status);
        Assert.Equal(0, test.EntitlementCount);
        await (await user.Client.PostAsync($"{Base}/{bad.Id}/connect", null)).ExpectErrorAsync(HttpStatusCode.Conflict, "CONNECTION_NOT_VERIFIED");
    }

    [Fact]
    public async Task Provider_rate_limits_and_timeouts_are_reported_as_test_failures()
    {
        var user = await f.CreateUserAsync();
        var limited = await user.CreateMockAsync(apiKey: "mock_rate_limited");
        var result = await user.TestConnectionAsync(limited.Id);
        Assert.False(result.Succeeded);
        Assert.Equal("PROVIDER_RATE_LIMITED", result.ErrorCode);
        Assert.Equal(0, result.RateLimit!.Remaining);

        var slow = await user.CreateMockAsync(apiKey: "mock_timeout");
        var pending = user.Client.PostAsync($"{Base}/{slow.Id}/test", null);
        for (var i = 0; i < 100 && !pending.IsCompleted; i++)
        {
            f.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(30);
        }

        var timedOut = await (await pending).ReadAsync<ConnectionTestResponse>(HttpStatusCode.OK);
        Assert.False(timedOut.Succeeded);
        Assert.Equal("PROVIDER_TIMEOUT", timedOut.ErrorCode);
    }

    [Fact]
    public async Task A_dropped_session_reconnects_with_backoff()
    {
        var user = await f.CreateUserAsync();
        var c = await user.CreateMockAsync(apiKey: "mock_flaky");
        await user.TestConnectionAsync(c.Id);
        await user.ConnectAsync(c.Id);
        var supervisor = f.NewSupervisor("worker-flaky");
        try
        {
            await f.DriveUntilAsync(user, c.Id, supervisor, h => h.Status == "Connected", "first session");
            var lost = await f.DriveUntilAsync(user, c.Id, supervisor, h => h.Status == "Reconnecting", "drop", advanceClock: true);
            Assert.Equal("PROVIDER_SESSION_LOST", lost.LastError!.Code);
            Assert.True(lost.ReconnectAttempts >= 1);
            Assert.NotNull(lost.NextRetryAt);

            var back = await f.DriveUntilAsync(user, c.Id, supervisor, h => h.Status == "Connected", "reconnected", advanceClock: true);
            Assert.Equal(0, back.ReconnectAttempts);
            Assert.Equal("PROVIDER_SESSION_LOST", back.LastError!.Code); // the last error stays visible
        }
        finally
        {
            await supervisor.ShutDownAsync(user, c.Id);
        }
    }

    [Fact]
    public async Task A_session_the_provider_refuses_fails_without_retrying()
    {
        var user = await f.CreateUserAsync();
        var c = await user.CreateMockAsync(apiKey: "mock_connect_rejected");
        Assert.True((await user.TestConnectionAsync(c.Id)).Succeeded);
        await user.ConnectAsync(c.Id);
        var supervisor = f.NewSupervisor("worker-rejected");
        try
        {
            var failed = await f.DriveUntilAsync(user, c.Id, supervisor, h => h.Status == "Failed", "failure");
            Assert.Equal("Disconnected", failed.DesiredState);
            Assert.Equal("PROVIDER_AUTH_FAILED", failed.LastError!.Code);
            await supervisor.ReconcileAsync(CancellationToken.None);
            Assert.False(supervisor.IsRunning(c.Id));
        }
        finally
        {
            await supervisor.ShutDownAsync(user, c.Id);
        }
    }

    [Fact]
    public async Task Only_one_worker_runs_a_session()
    {
        var user = await f.CreateUserAsync();
        var c = await user.CreateMockAsync();
        await user.TestConnectionAsync(c.Id);
        await user.ConnectAsync(c.Id);
        var a = f.NewSupervisor("worker-a");
        var b = f.NewSupervisor("worker-b");
        try
        {
            await Task.WhenAll(a.ReconcileAsync(CancellationToken.None), b.ReconcileAsync(CancellationToken.None));
            await f.DriveUntilAsync(user, c.Id, a, h => h.Status == "Connected", "connected");
            await b.ReconcileAsync(CancellationToken.None);
            Assert.True(a.IsRunning(c.Id) ^ b.IsRunning(c.Id));

            // When the owner stops, it hands the lease back and the other worker takes over.
            var (owner, other) = a.IsRunning(c.Id) ? (a, b) : (b, a);
            await owner.StopAsync(CancellationToken.None);
            Assert.Equal("Connecting", (await user.HealthAsync(c.Id)).Status);
            await f.DriveUntilAsync(user, c.Id, other, h => h.Status == "Connected", "taken over");
            Assert.True(other.IsRunning(c.Id));
        }
        finally
        {
            await a.ShutDownAsync(user, c.Id);
            await b.ShutDownAsync(user, c.Id);
        }
    }

    [Fact]
    public async Task Deleting_a_connected_connection_closes_its_session()
    {
        var user = await f.CreateUserAsync();
        var c = await user.CreateMockAsync();
        await user.TestConnectionAsync(c.Id);
        await user.ConnectAsync(c.Id);
        var supervisor = f.NewSupervisor("worker-delete");
        try
        {
            await f.DriveUntilAsync(user, c.Id, supervisor, h => h.Status == "Connected", "connected");
            await (await user.Client.DeleteAsync($"{Base}/{c.Id}")).ExpectAsync(HttpStatusCode.NoContent);
            await supervisor.ReconcileAsync(CancellationToken.None);
            Assert.False(supervisor.IsRunning(c.Id));
        }
        finally
        {
            await supervisor.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Credentials_can_be_replaced_only_while_disconnected()
    {
        var user = await f.CreateUserAsync();
        var c = await user.CreateMockAsync();
        await user.TestConnectionAsync(c.Id);
        await user.ConnectAsync(c.Id);
        var replace = new ReplaceProviderCredentialsRequest(null, new Dictionary<string, string> { ["apiKey"] = "mock_rotated_key_9999", ["apiSecret"] = "another-secret" });
        await (await user.Client.PutAsJsonAsync($"{Base}/{c.Id}/credentials", replace)).ExpectErrorAsync(HttpStatusCode.Conflict, "CONNECTION_ACTIVE");

        await user.DisconnectAsync(c.Id);
        var replaced = await (await user.Client.PutAsJsonAsync($"{Base}/{c.Id}/credentials", replace)).ReadAsync<ProviderConnectionDto>(HttpStatusCode.OK);
        Assert.Equal("Untested", replaced.Status);
        Assert.Null(replaced.LastTest);
        Assert.Equal("…9999", replaced.CredentialHints["apiKey"]);
        Assert.Empty(replaced.Settings);
        var entitlements = await (await user.Client.GetAsync($"{Base}/{c.Id}/entitlements")).ReadAsync<List<ProviderEntitlementDto>>(HttpStatusCode.OK);
        Assert.Empty(entitlements);
    }

    [Fact]
    public async Task Settings_can_be_renamed_and_segments_chosen_from_what_the_account_offers()
    {
        var user = await f.CreateUserAsync();
        var c = await user.CreateMockAsync(apiKey: "mock_no_derivatives");
        await user.TestConnectionAsync(c.Id);

        var updated = await (await user.Client.PatchAsJsonAsync($"{Base}/{c.Id}",
                new UpdateProviderConnectionRequest("Renamed", new Dictionary<string, IReadOnlyList<string>> { ["MOCK"] = ["cash", "INDEX"] })))
            .ReadAsync<ProviderConnectionDto>(HttpStatusCode.OK);
        Assert.Equal("Renamed", updated.DisplayName);
        Assert.Equal(["CASH", "INDEX"], updated.SelectedSegments["MOCK"]);

        // This account has no derivatives entitlement, so FO cannot be chosen.
        await (await user.Client.PatchAsJsonAsync($"{Base}/{c.Id}",
                new UpdateProviderConnectionRequest(null, new Dictionary<string, IReadOnlyList<string>> { ["MOCK"] = ["FO"] })))
            .ExpectErrorAsync(HttpStatusCode.BadRequest, "SEGMENT_UNKNOWN");
    }

    [Fact]
    public async Task Invalid_requests_are_rejected()
    {
        var user = await f.CreateUserAsync();
        await (await user.Client.PostAsJsonAsync(Base, MockRequest() with { Environment = "Live" }))
            .ExpectErrorAsync(HttpStatusCode.BadRequest, "ENVIRONMENT_NOT_SUPPORTED");
        await (await user.Client.PostAsJsonAsync(Base, MockRequest() with { ProviderCode = "GLOBALDATAFEEDS" }))
            .ExpectErrorAsync(HttpStatusCode.BadRequest, "ENVIRONMENT_NOT_SUPPORTED");
        await (await user.Client.PostAsJsonAsync(Base, MockRequest() with { ProviderCode = "UNKNOWN" }))
            .ExpectErrorAsync(HttpStatusCode.NotFound, "PROVIDER_NOT_FOUND");
        var error = await (await user.Client.PostAsJsonAsync(Base, MockRequest() with { Secrets = new Dictionary<string, string> { ["apiKey"] = "mock_x" } }))
            .ExpectErrorAsync(HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        Assert.Contains("secrets.apiSecret", error.Details!.Keys);

        await user.CreateMockAsync(name: "Same name");
        await (await user.Client.PostAsJsonAsync(Base, MockRequest(name: "same NAME"))).ExpectErrorAsync(HttpStatusCode.Conflict, "CONNECTION_NAME_TAKEN");
    }

    [Fact]
    public async Task The_plan_limits_how_many_connections_a_workspace_may_have()
    {
        var user = await f.CreateUserAsync(); // 14-day Professional trial: two connections
        await user.CreateMockAsync();
        await user.CreateMockAsync();
        await (await user.Client.PostAsJsonAsync(Base, MockRequest())).ExpectErrorAsync(HttpStatusCode.Conflict, "PLAN_LIMIT_REACHED");
    }
}
