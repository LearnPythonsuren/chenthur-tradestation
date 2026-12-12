using System.Net;
using System.Net.Http.Json;
using TradeStation.Contracts.Auth;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Tenancy;
using TradeStation.Testing;

namespace TradeStation.IntegrationTests;

public class AuthFlowTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Register_verify_login_creates_owner_of_a_new_workspace_in_india_time()
    {
        var email = TestApi.NewEmail();
        await f.RegisterAsync(email, tenantName: "Asha Capital");
        using var client = f.CreateApiClient();

        await (await client.PostLoginAsync(email, TestApi.Password)).ExpectErrorAsync(HttpStatusCode.Forbidden, "AUTH_EMAIL_NOT_VERIFIED");

        await f.VerifyAsync(email);
        var login = await (await client.PostLoginAsync(email, TestApi.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK);
        Assert.False(login.MfaRequired);
        Assert.NotNull(login.Tokens!.RefreshToken);
        client.UseBearer(login.Tokens.AccessToken);

        var me = await (await client.GetAsync("/api/v1/auth/me")).ReadAsync<MeResponse>(HttpStatusCode.OK);
        Assert.Equal(email, me.Email);
        Assert.Equal("TenantOwner", me.TenantRole);
        Assert.Equal("None", me.PlatformRole);
        Assert.Equal("Asha Capital", me.TenantName);
        Assert.Equal("Asia/Kolkata", me.Timezone);
        Assert.True(me.EmailVerified);
        Assert.Contains("pwd", me.AuthMethods);
        Assert.DoesNotContain("mfa", me.AuthMethods);
    }

    [Fact]
    public async Task Verification_token_is_single_use()
    {
        var email = TestApi.NewEmail();
        await f.RegisterAsync(email);
        var token = f.Emails.LatestToken(email, "/verify-email")!;
        using var client = f.CreateApiClient();
        await (await client.PostAsJsonAsync("/api/v1/auth/verify-email", new VerifyEmailRequest(token))).ExpectAsync(HttpStatusCode.NoContent);
        await (await client.PostAsJsonAsync("/api/v1/auth/verify-email", new VerifyEmailRequest(token))).ExpectErrorAsync(HttpStatusCode.BadRequest, "AUTH_TOKEN_INVALID");
    }

    [Fact]
    public async Task Registration_accepts_a_valid_iana_timezone_and_rejects_an_invalid_one()
    {
        var email = TestApi.NewEmail();
        await f.RegisterAsync(email, timezone: "America/New_York");
        await f.VerifyAsync(email);
        using var client = f.CreateApiClient();
        var tokens = (await (await client.PostLoginAsync(email, TestApi.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK)).Tokens!;
        client.UseBearer(tokens.AccessToken);
        Assert.Equal("America/New_York", (await client.GetFromJsonAsync<MeResponse>("/api/v1/auth/me"))!.Timezone);

        var bad = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(TestApi.NewEmail(), TestApi.Password, "X", null, "Mars/Base"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Duplicate_registration_looks_identical_and_notifies_the_real_owner()
    {
        var email = TestApi.NewEmail();
        using var client = f.CreateApiClient();
        var first = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, TestApi.Password, "A"));
        var second = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, TestApi.Password, "B"));
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Equal(2, f.Emails.To(email).Count);
    }

    [Theory]
    [InlineData("short1!A")]
    [InlineData("password1234")]
    [InlineData("aaaaaaaaaaaaaaaa")]
    public async Task Weak_passwords_are_rejected(string password)
    {
        using var client = f.CreateApiClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(TestApi.NewEmail(), password, "W"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var error = (await res.Content.ReadFromJsonAsync<ErrorEnvelope>())!.Error;
        Assert.StartsWith("VALIDATION_", error.Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_user_fail_identically()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        var wrong = await (await client.PostLoginAsync(user.Email, "Wrong-Password-123!")).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_CREDENTIALS");
        var unknown = await (await client.PostLoginAsync(TestApi.NewEmail(), "Wrong-Password-123!")).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_CREDENTIALS");
        Assert.Equal(wrong.Message, unknown.Message);
    }

    [Fact]
    public async Task Web_login_sets_a_hardened_refresh_cookie_and_refresh_uses_it()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        var res = await client.PostLoginAsync(user.Email, user.Password, delivery: TokenDelivery.Cookie);
        var login = await res.ReadAsync<LoginResponse>(HttpStatusCode.OK);
        Assert.Null(login.Tokens!.RefreshToken); // never exposed to browser JavaScript

        var cookie = res.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ts_rt=", StringComparison.Ordinal)).ToLowerInvariant();
        Assert.Contains("httponly", cookie, StringComparison.Ordinal);
        Assert.Contains("secure", cookie, StringComparison.Ordinal);
        Assert.Contains("samesite=strict", cookie, StringComparison.Ordinal);
        Assert.Contains("path=/api/v1/auth", cookie, StringComparison.Ordinal);

        var refreshed = await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest())).ReadAsync<TokenResponse>(HttpStatusCode.OK);
        Assert.NotEqual(login.Tokens.AccessToken, refreshed.AccessToken);
        Assert.Null(refreshed.RefreshToken);
        Assert.Equal(login.Tokens.SessionId, refreshed.SessionId);
    }

    [Fact]
    public async Task Refresh_rotates_and_reuse_of_an_old_token_revokes_the_whole_session()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        var rt1 = user.Tokens.RefreshToken!;
        var second = await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(rt1))).ReadAsync<TokenResponse>(HttpStatusCode.OK);
        Assert.NotEqual(rt1, second.RefreshToken);

        await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(rt1))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");
        await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(second.RefreshToken))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");

        var audit = await user.Client.GetFromJsonAsync<PagedResult<AuditEventDto>>("/api/v1/tenant/audit-events?pageSize=100");
        Assert.Contains(audit!.Items, e => e.Action == "auth.refresh.reuse_detected");
    }

    [Fact]
    public async Task Access_tokens_expire_after_ten_minutes()
    {
        var user = await f.CreateUserAsync();
        await (await user.Client.GetAsync("/api/v1/auth/me")).ExpectAsync(HttpStatusCode.OK);
        f.Clock.Advance(TimeSpan.FromMinutes(11));
        await (await user.Client.GetAsync("/api/v1/auth/me")).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
    }

    [Fact]
    public async Task Refresh_tokens_expire()
    {
        var user = await f.CreateUserAsync();
        f.Clock.Advance(TimeSpan.FromDays(15));
        using var client = f.CreateApiClient();
        await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(user.Tokens.RefreshToken))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var user = await f.CreateUserAsync();
        await (await user.Client.PostAsJsonAsync("/api/v1/auth/logout", new LogoutRequest(user.Tokens.RefreshToken))).ExpectAsync(HttpStatusCode.NoContent);
        using var client = f.CreateApiClient();
        await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(user.Tokens.RefreshToken))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task Sessions_can_be_listed_and_revoked_individually()
    {
        var user = await f.CreateUserAsync();
        using var other = f.CreateApiClient();
        var otherTokens = (await (await other.PostLoginAsync(user.Email, user.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK)).Tokens!;

        var sessions = (await user.Client.GetFromJsonAsync<List<SessionDto>>("/api/v1/auth/sessions"))!;
        Assert.Equal(2, sessions.Count);
        Assert.Single(sessions, s => s.Current);
        Assert.Equal(user.Tokens.SessionId, sessions.Single(s => s.Current).Id);

        await (await user.Client.DeleteAsync($"/api/v1/auth/sessions/{otherTokens.SessionId}")).ExpectAsync(HttpStatusCode.NoContent);
        await (await other.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(otherTokens.RefreshToken))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");
        Assert.Single((await user.Client.GetFromJsonAsync<List<SessionDto>>("/api/v1/auth/sessions"))!);
        await (await user.Client.DeleteAsync($"/api/v1/auth/sessions/{Guid.NewGuid()}")).ExpectErrorAsync(HttpStatusCode.NotFound, "SESSION_NOT_FOUND");
    }

    [Fact]
    public async Task Password_reset_replaces_the_password_and_signs_out_everywhere()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        await (await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(user.Email))).ExpectAsync(HttpStatusCode.Accepted);
        var token = f.Emails.LatestToken(user.Email, "/reset-password")!;
        const string newPassword = "Brand-New-Passphrase-77";

        await (await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, newPassword))).ExpectAsync(HttpStatusCode.NoContent);
        await (await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, newPassword + "x"))).ExpectErrorAsync(HttpStatusCode.BadRequest, "AUTH_TOKEN_INVALID");

        await (await client.PostLoginAsync(user.Email, user.Password)).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_CREDENTIALS");
        await (await client.PostLoginAsync(user.Email, newPassword)).ExpectAsync(HttpStatusCode.OK);
        await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(user.Tokens.RefreshToken))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task Password_reset_token_expires()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        await client.PostAsJsonAsync("/api/v1/auth/forgot-password", new ForgotPasswordRequest(user.Email));
        var token = f.Emails.LatestToken(user.Email, "/reset-password")!;
        f.Clock.Advance(TimeSpan.FromHours(2));
        await (await client.PostAsJsonAsync("/api/v1/auth/reset-password", new ResetPasswordRequest(token, "Another-Passphrase-88"))).ExpectErrorAsync(HttpStatusCode.BadRequest, "AUTH_TOKEN_INVALID");
    }

    [Fact]
    public async Task Change_password_requires_the_current_one_and_keeps_only_this_session()
    {
        var user = await f.CreateUserAsync();
        using var other = f.CreateApiClient();
        var otherTokens = (await (await other.PostLoginAsync(user.Email, user.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK)).Tokens!;

        await (await user.Client.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest("not-it-at-all-123", "Changed-Passphrase-99")))
            .ExpectErrorAsync(HttpStatusCode.BadRequest, "AUTH_INVALID_PASSWORD");
        await (await user.Client.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest(user.Password, "Changed-Passphrase-99")))
            .ExpectAsync(HttpStatusCode.NoContent);

        await (await other.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(otherTokens.RefreshToken))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");
        await (await user.Client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(user.Tokens.RefreshToken))).ExpectAsync(HttpStatusCode.OK);
        Assert.Contains(f.Emails.To(user.Email), m => m.Subject.Contains("password", StringComparison.OrdinalIgnoreCase) && m.Subject.Contains("changed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Sign_in_from_a_new_device_is_notified_but_a_known_device_is_not()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        await (await client.PostLoginAsync(user.Email, user.Password, deviceId: "device-A")).ExpectAsync(HttpStatusCode.OK);
        var before = f.Emails.To(user.Email).Count;
        await (await client.PostLoginAsync(user.Email, user.Password, deviceId: "device-A")).ExpectAsync(HttpStatusCode.OK);
        Assert.Equal(before, f.Emails.To(user.Email).Count);
        await (await client.PostLoginAsync(user.Email, user.Password, deviceId: "device-B")).ExpectAsync(HttpStatusCode.OK);
        Assert.Equal(before + 1, f.Emails.To(user.Email).Count);
    }

    [Fact]
    public async Task Five_failures_lock_the_account_even_for_the_correct_password()
    {
        var user = await f.CreateUserAsync();
        using var client = f.CreateApiClient();
        for (var i = 0; i < 5; i++)
        {
            await client.PostLoginAsync(user.Email, "Wrong-Password-123!");
        }

        var locked = await client.PostLoginAsync(user.Email, user.Password);
        await locked.ExpectErrorAsync((HttpStatusCode)423, "AUTH_ACCOUNT_LOCKED");
        Assert.True(locked.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        f.Clock.Advance(TimeSpan.FromMinutes(16));
        await (await client.PostLoginAsync(user.Email, user.Password)).ExpectAsync(HttpStatusCode.OK);
    }
}
