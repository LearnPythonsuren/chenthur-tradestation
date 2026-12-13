using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Testing;

namespace TradeStation.IntegrationTests;

public class HostTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Migrations_apply_on_a_clean_database_and_leave_nothing_pending()
    {
        var (applied, pending) = await f.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            return ((await db.Database.GetAppliedMigrationsAsync()).ToList(), (await db.Database.GetPendingMigrationsAsync()).ToList());
        });
        Assert.NotEmpty(applied);
        Assert.Empty(pending);
    }

    [Fact]
    public async Task Plans_are_seeded_from_configuration_with_decimal_prices()
    {
        var plans = await f.WithScopeAsync(async sp =>
            await sp.GetRequiredService<AppDbContext>().Plans.OrderBy(p => p.Price).Select(p => new { p.Code, p.Price, p.Currency }).ToListAsync());
        Assert.Equal(["STARTER", "PROFESSIONAL", "ULTIMATE"], plans.Select(p => p.Code));
        Assert.Equal([999m, 2499m, 4999m], plans.Select(p => p.Price));
        Assert.All(plans, p => Assert.Equal("INR", p.Currency));
    }

    [Fact]
    public async Task Health_endpoints_report_live_and_ready()
    {
        using var client = f.CreateApiClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var body = await ready.Content.ReadAsStringAsync();
        Assert.Contains("postgres", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Host=", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task System_info_reports_live_trading_unavailable_and_india_default_timezone()
    {
        using var client = f.CreateApiClient();
        var info = await client.GetFromJsonAsync<JsonElement>("/api/v1/system/info");
        Assert.Equal("Chenthur TradeStation", info.GetProperty("product").GetString());
        Assert.Equal("Chenthur Info Tech", info.GetProperty("vendor").GetString());
        Assert.Equal("Asia/Kolkata", info.GetProperty("defaultTimezone").GetString());
        Assert.False(info.GetProperty("liveTradingAvailable").GetBoolean());
        Assert.False(info.GetProperty("demoMode").GetBoolean());
    }

    [Fact]
    public async Task Responses_carry_correlation_id_and_security_headers()
    {
        using var client = f.CreateApiClient();
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/system/info");
        req.Headers.Add("X-Correlation-Id", "test-corr-123");
        var res = await client.SendAsync(req);
        Assert.Equal("test-corr-123", res.Headers.GetValues("X-Correlation-Id").Single());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", res.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task Expected_client_errors_are_not_logged_as_server_errors()
    {
        using var client = f.CreateApiClient();
        await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = "nope" });
        await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "nobody@example.test", password = "Wrong-Password-123!" });
        await client.PostAsJsonAsync("/api/v1/auth/register", new { email = "bad", password = "", displayName = "" });
        await client.GetAsync("/api/v1/auth/me");
        Assert.DoesNotContain(f.Logs.Lines, l => l.StartsWith("Error ", StringComparison.Ordinal) || l.StartsWith("Critical ", StringComparison.Ordinal));
    }
}
