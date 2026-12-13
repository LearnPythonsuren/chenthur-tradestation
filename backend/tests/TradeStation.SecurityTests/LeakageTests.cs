using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TradeStation.Contracts.Admin;
using TradeStation.Contracts.Auth;
using TradeStation.Contracts.Licensing;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Testing;

namespace TradeStation.SecurityTests;

/// <summary>Secrets must never be stored in clear, logged or echoed back.</summary>
public class LeakageTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    private async Task<string> DumpDatabaseAsync()
    {
        await using var conn = new NpgsqlConnection(f.ConnectionString);
        await conn.OpenAsync();
        var tables = new List<string>();
        await using (var cmd = new NpgsqlCommand("SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var sb = new StringBuilder();
        foreach (var table in tables)
        {
            await using var cmd = new NpgsqlCommand($"SELECT t::text FROM \"{table}\" t", conn);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                sb.AppendLine(reader.GetString(0));
            }
        }

        return sb.ToString();
    }

    [Fact]
    public async Task Passwords_tokens_licence_keys_and_mfa_secrets_are_not_stored_or_logged_in_clear()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var email = TestApi.NewEmail("leak");
        await f.RegisterAsync(email);
        var verifyToken = f.Emails.LatestToken(email, "/verify-email")!;
        await f.VerifyAsync(email);
        var user = await f.CreateUserAsync(TestApi.NewEmail("leak2"));
        var (secret, recovery) = await f.EnrollMfaAsync(user);
        await user.Client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(user.Email));
        var resetToken = f.Emails.LatestToken(user.Email, "/reset-password")!;
        var issued = await (await owner.Client.PostAsJsonAsync("/api/v1/admin/licences", new IssueLicenceRequest(user.Me.TenantId, "STARTER")))
            .ReadAsync<IssueLicenceResponse>(HttpStatusCode.Created);
        var activation = await (await user.Client.PostAsJsonAsync("/api/v1/licences/activate", new ActivateDeviceRequest("leak-test-device-fingerprint", "D", issued.LicenceKey)))
            .ReadAsync<ActivateDeviceResponse>(HttpStatusCode.OK);

        var secrets = new Dictionary<string, string>
        {
            ["password"] = TestApi.Password,
            ["access token"] = user.Tokens.AccessToken,
            ["refresh token"] = user.Tokens.RefreshToken!,
            ["verification token"] = verifyToken,
            ["reset token"] = resetToken,
            ["licence key"] = issued.LicenceKey,
            ["licence key body"] = issued.LicenceKey[4..],
            ["TOTP secret (base32)"] = TradeStation.Application.Security.Base32.Encode(secret),
            ["TOTP secret (hex)"] = Convert.ToHexString(secret).ToLowerInvariant(),
            ["recovery code"] = recovery[0],
            ["device fingerprint"] = "leak-test-device-fingerprint",
            ["licence token"] = activation.LicenceToken,
            ["JWT signing key"] = f.Secrets["Jwt:SigningKey"]!,
            ["encryption key"] = f.Secrets["Secrets:Keys:v1"]!,
        };

        var db = await DumpDatabaseAsync();
        Assert.Contains("$argon2id$", db, StringComparison.Ordinal); // sanity: the dump really contains user rows
        var logs = string.Join('\n', f.Logs.Lines);
        Assert.NotEmpty(f.Logs.Lines);
        foreach (var (name, value) in secrets)
        {
            Assert.False(db.Contains(value, StringComparison.OrdinalIgnoreCase), $"{name} found in the database");
            Assert.False(logs.Contains(value, StringComparison.OrdinalIgnoreCase), $"{name} found in the logs");
        }
    }

    [Fact]
    public async Task Api_responses_never_include_hashes_or_secrets()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var user = await f.CreateUserAsync();
        var bodies = new[]
        {
            await user.Client.GetStringAsync("/api/v1/auth/me"),
            await user.Client.GetStringAsync("/api/v1/auth/sessions"),
            await user.Client.GetStringAsync("/api/v1/tenant/members"),
            await user.Client.GetStringAsync("/api/v1/licences"),
            await owner.Client.GetStringAsync($"/api/v1/admin/tenants?search={Uri.EscapeDataString(user.Email)}"),
            await owner.Client.GetStringAsync($"/api/v1/admin/tenants/{user.Me.TenantId}/licences"),
            await owner.Client.GetStringAsync("/api/v1/admin/audit-events?pageSize=200"),
        };
        foreach (var body in bodies)
        {
            Assert.DoesNotContain("argon2", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("keyHash", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tokenHash", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mfaSecret", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(user.Tokens.RefreshToken!, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Forgot_password_does_not_reveal_whether_an_account_exists()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        var known = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(user.Email));
        var unknown = await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(TestApi.NewEmail()));
        Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());

        var resendKnown = await client.PostAsJsonAsync("/api/v1/auth/resend-verification", new ResendVerificationRequest(user.Email));
        var resendUnknown = await client.PostAsJsonAsync("/api/v1/auth/resend-verification", new ResendVerificationRequest(TestApi.NewEmail()));
        Assert.Equal(await resendKnown.Content.ReadAsStringAsync(), await resendUnknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Errors_do_not_leak_internals()
    {
        using var client = f.CreateApiClient();
        var res = await client.PostAsync("/api/v1/auth/login", new StringContent("{ not json", Encoding.UTF8, "application/json"));
        var body = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("REQUEST_INVALID", body, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", body, StringComparison.Ordinal);
        Assert.DoesNotContain("TradeStation.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Npgsql", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tenant_search_is_parameterised()
    {
        var owner = await f.CreatePlatformOwnerAsync();
        var res = await owner.Client.GetAsync("/api/v1/admin/tenants?search=" + Uri.EscapeDataString("' OR 1=1; DROP TABLE users; --"));
        await res.ExpectAsync(HttpStatusCode.OK);
        Assert.True(await f.WithScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().Users.AnyAsync()));
    }

    [Fact]
    public async Task Responses_are_not_cacheable_and_cross_origin_requests_are_not_allowed_by_default()
    {
        var user = await f.CreateUserAsync();
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        req.Headers.Add("Origin", "https://evil.example");
        var res = await user.Client.SendAsync(req);
        Assert.True(res.Headers.CacheControl?.NoStore);
        Assert.False(res.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Live_trading_is_not_available_and_no_order_endpoints_exist()
    {
        using var client = f.CreateApiClient();
        var info = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/system/info");
        Assert.False(info.GetProperty("liveTradingAvailable").GetBoolean());
        Assert.DoesNotContain(Routes.All(f), r => r.Pattern.Contains("/orders", StringComparison.OrdinalIgnoreCase)
            || r.Pattern.Contains("/broker", StringComparison.OrdinalIgnoreCase));
    }
}
