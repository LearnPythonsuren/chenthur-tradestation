using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TradeStation.Contracts.MarketData;
using TradeStation.Domain.Tenancy;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Testing;
using static TradeStation.Testing.ProviderTestKit;

namespace TradeStation.SecurityTests;

/// <summary>Data-provider credentials: tenant isolation, role checks, and no clear-text secret anywhere.</summary>
public class ProviderSecurityTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    private static readonly string[] ManagerOnly =
    [
        "POST " + Base,
        "PATCH " + Base + "/{id}",
        "PUT " + Base + "/{id}/credentials",
        "POST " + Base + "/{id}/test",
        "POST " + Base + "/{id}/connect",
        "POST " + Base + "/{id}/disconnect",
        "DELETE " + Base + "/{id}",
    ];

    private static readonly string[] Reads =
    [
        Base + "/{id}",
        Base + "/{id}/health",
        Base + "/{id}/entitlements",
    ];

    private static HttpRequestMessage Request(string route, Guid id)
    {
        var parts = route.Split(' ', 2);
        var (method, path) = parts.Length == 2 ? (parts[0], parts[1]) : ("GET", parts[0]);
        var req = new HttpRequestMessage(new HttpMethod(method), path.Replace("{id}", id.ToString(), StringComparison.Ordinal));
        if (method is "POST" or "PUT" or "PATCH")
        {
            req.Content = method == "PUT"
                ? JsonContent.Create(new ReplaceProviderCredentialsRequest(null, new Dictionary<string, string> { ["apiKey"] = "mock_attacker_key", ["apiSecret"] = "attacker-secret" }))
                : JsonContent.Create(MockRequest());
        }

        return req;
    }

    [Fact]
    public async Task Another_tenant_cannot_see_or_touch_my_data_connections()
    {
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        var mine = await a.CreateMockAsync(name: "Tenant A feed");
        await a.TestConnectionAsync(mine.Id);

        foreach (var route in Reads.Concat(ManagerOnly.Where(r => r.Contains("{id}", StringComparison.Ordinal))))
        {
            var res = await b.Client.SendAsync(Request(route, mine.Id));
            Assert.True(res.StatusCode == HttpStatusCode.NotFound, $"{route} returned {(int)res.StatusCode}");
            await res.ExpectErrorAsync(HttpStatusCode.NotFound, "CONNECTION_NOT_FOUND");
        }

        var bList = await (await b.Client.GetAsync(Base)).ReadAsync<List<ProviderConnectionDto>>(HttpStatusCode.OK);
        Assert.Empty(bList);

        // Nothing changed on A's side.
        var after = await (await a.Client.GetAsync($"{Base}/{mine.Id}")).ReadAsync<ProviderConnectionDto>(HttpStatusCode.OK);
        Assert.Equal("Tenant A feed", after.DisplayName);
        Assert.Equal("Verified", after.Status);
        Assert.Equal("Disconnected", after.DesiredState);
        Assert.Equal(mine.CredentialHints, after.CredentialHints);
    }

    [Fact]
    public async Task A_tenant_id_in_the_request_body_is_ignored()
    {
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        var body = new
        {
            providerCode = "MOCK",
            displayName = "Smuggled",
            environment = "Sandbox",
            tenantId = b.Me.TenantId,
            secrets = new Dictionary<string, string> { ["apiKey"] = "mock_valid_key", ["apiSecret"] = "secret-value" },
        };
        var created = await (await a.Client.PostAsJsonAsync(Base, body)).ReadAsync<ProviderConnectionDto>(HttpStatusCode.Created);

        Assert.Empty(await (await b.Client.GetAsync(Base)).ReadAsync<List<ProviderConnectionDto>>(HttpStatusCode.OK));
        var tenant = await f.WithScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().ProviderConnections.IgnoreQueryFilters()
            .Where(c => c.Id == created.Id).Select(c => c.TenantId).SingleAsync());
        Assert.Equal(a.Me.TenantId, tenant);
    }

    [Theory]
    [InlineData(TenantRole.ReadOnly)]
    [InlineData(TenantRole.Trader)]
    [InlineData(TenantRole.StrategyOperator)]
    public async Task Members_who_do_not_manage_data_connections_can_view_but_not_change_them(TenantRole role)
    {
        var owner = await f.CreateUserAsync();
        var connection = await owner.CreateMockAsync();
        await f.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var membership = await db.TenantUsers.IgnoreQueryFilters().SingleAsync(m => m.UserId == owner.Me.UserId);
            membership.ChangeRole(role);
            await db.SaveChangesAsync();
            return 0;
        });
        using var member = await f.LoginWithPasswordAsync(owner);

        await (await member.GetAsync(Base)).ExpectAsync(HttpStatusCode.OK);
        foreach (var route in Reads)
        {
            await (await member.SendAsync(Request(route, connection.Id))).ExpectAsync(HttpStatusCode.OK);
        }

        foreach (var route in ManagerOnly)
        {
            var res = await member.SendAsync(Request(route, connection.Id));
            Assert.True(res.StatusCode == HttpStatusCode.Forbidden, $"{role}: {route} returned {(int)res.StatusCode}");
        }

        var unchanged = await (await member.GetAsync($"{Base}/{connection.Id}")).ReadAsync<ProviderConnectionDto>(HttpStatusCode.OK);
        Assert.Equal(connection.DisplayName, unchanged.DisplayName);
        Assert.Equal("Untested", unchanged.Status);
    }

    [Fact]
    public async Task Provider_secrets_are_never_returned_stored_or_logged_in_clear()
    {
        const string apiKey = "mock_leakcheck_9f3b2c71d0a4e8";
        const string apiSecret = "Sx-leakcheck-7d1e6a0b94c2f3";
        var user = await f.CreateUserAsync();
        var connection = await user.CreateMockAsync(apiKey: apiKey, apiSecret: apiSecret);
        var test = await user.TestConnectionAsync(connection.Id);
        Assert.True(test.Succeeded);

        // Rejected input must not be echoed back either.
        var rejected = await (await user.Client.PutAsJsonAsync($"{Base}/{connection.Id}/credentials",
                new ReplaceProviderCredentialsRequest(null, new Dictionary<string, string> { ["apiKey"] = apiKey + "\u0007", ["apiSecret"] = apiSecret, ["extra-" + apiSecret] = "x" })))
            .Content.ReadAsStringAsync();

        await user.ConnectAsync(connection.Id);
        var supervisor = f.NewSupervisor("worker-leak");
        try
        {
            await f.DriveUntilAsync(user, connection.Id, supervisor, h => h.EventsReceived >= 1, "events", advanceClock: true);
        }
        finally
        {
            await supervisor.ShutDownAsync(user, connection.Id);
        }

        var bodies = new List<string>
        {
            rejected,
            await user.Client.GetStringAsync(Base),
            await user.Client.GetStringAsync($"{Base}/{connection.Id}"),
            await user.Client.GetStringAsync($"{Base}/{connection.Id}/health"),
            await user.Client.GetStringAsync($"{Base}/{connection.Id}/entitlements"),
            await user.Client.GetStringAsync("/api/v1/tenant/audit-events?pageSize=200"),
        };
        foreach (var body in bodies)
        {
            Assert.DoesNotContain(apiKey, body, StringComparison.Ordinal);
            Assert.DoesNotContain(apiSecret, body, StringComparison.Ordinal);
            Assert.DoesNotContain("ciphertext", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("nonce", body, StringComparison.OrdinalIgnoreCase);
        }

        var db = await DatabaseDump.ReadAllAsync(f.ConnectionString);
        Assert.Contains(connection.Id.ToString(), db, StringComparison.Ordinal); // sanity: the dump has the row
        var logs = string.Join('\n', f.Logs.Lines);
        Assert.NotEmpty(f.Logs.Lines);
        foreach (var value in new[] { apiKey, apiSecret, apiKey[..20], apiSecret[..20] })
        {
            Assert.False(db.Contains(value, StringComparison.Ordinal), $"'{value}' found in the database");
            Assert.False(logs.Contains(value, StringComparison.Ordinal), $"'{value}' found in the logs");
        }

        // The ciphertext really is there, bound to the active key version.
        await using var conn = new NpgsqlConnection(f.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT length(credential_ciphertext), credential_key_version FROM provider_connections WHERE id = @id", conn);
        cmd.Parameters.AddWithValue("id", connection.Id);
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.True(reader.GetInt32(0) > apiKey.Length + apiSecret.Length);
        Assert.Equal("v1", reader.GetString(1));
    }

    [Fact]
    public async Task Ciphertext_copied_to_another_tenants_connection_cannot_be_decrypted()
    {
        var a = await f.CreateUserAsync();
        var b = await f.CreateUserAsync();
        var victim = await a.CreateMockAsync(apiKey: "mock_victim_key_0001");
        var attacker = await b.CreateMockAsync(apiKey: "mock_attacker_key_02");

        await using (var conn = new NpgsqlConnection(f.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                """
                UPDATE provider_connections t SET
                    credential_ciphertext = s.credential_ciphertext, credential_nonce = s.credential_nonce,
                    credential_tag = s.credential_tag, credential_key_version = s.credential_key_version
                FROM provider_connections s WHERE s.id = @src AND t.id = @dst
                """,
                conn);
            cmd.Parameters.AddWithValue("src", victim.Id);
            cmd.Parameters.AddWithValue("dst", attacker.Id);
            Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        }

        var result = await b.TestConnectionAsync(attacker.Id);
        Assert.False(result.Succeeded);
        Assert.Equal("CREDENTIALS_UNREADABLE", result.ErrorCode);
        Assert.Equal("TestFailed", result.Connection.Status);
        Assert.Equal(0, result.EntitlementCount);
    }

    [Theory]
    [InlineData("ws://127.0.0.1:6379")] // the platform's own Redis
    [InlineData("ws://169.254.169.254/")] // cloud metadata
    [InlineData("ws://10.0.0.5:5432")] // a private database
    [InlineData("ws://localhost:8080")]
    public async Task A_vendor_endpoint_cannot_point_at_internal_services(string endpoint)
    {
        var user = await f.CreateUserAsync();
        var created = await (await user.Client.PostAsJsonAsync(Base, GdfRequest(endpoint))).ReadAsync<ProviderConnectionDto>(HttpStatusCode.Created);
        var result = await user.TestConnectionAsync(created.Id);
        Assert.False(result.Succeeded);
        Assert.Equal("PROVIDER_INVALID_CONFIGURATION", result.ErrorCode);
        Assert.Contains("private, loopback or reserved", result.Connection.LastTest!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_one_session_provider_cannot_be_tested_while_connected()
    {
        var user = await f.CreateUserAsync();
        var created = await (await user.Client.PostAsJsonAsync(Base, GdfRequest("wss://feed.example.com:4575"))).ReadAsync<ProviderConnectionDto>(HttpStatusCode.Created);
        await f.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var row = await db.ProviderConnections.IgnoreQueryFilters().SingleAsync(c => c.Id == created.Id);
            row.RecordTestResult(true, null, "ok", 10, null, f.Clock.GetUtcNow());
            row.RequestConnect(f.Clock.GetUtcNow());
            return await db.SaveChangesAsync();
        });

        // Testing would open a second session with the same key and cut off the live one.
        await (await user.Client.PostAsync($"{Base}/{created.Id}/test", null)).ExpectErrorAsync(HttpStatusCode.Conflict, "TEST_WHILE_CONNECTED");
    }

    private static CreateProviderConnectionRequest GdfRequest(string endpoint) =>
        new("GLOBALDATAFEEDS", "GDF " + Guid.NewGuid().ToString("N")[..8], "Live",
            new Dictionary<string, string> { ["endpoint"] = endpoint },
            new Dictionary<string, string> { ["apiKey"] = "gdf-test-key-0001" });
}
