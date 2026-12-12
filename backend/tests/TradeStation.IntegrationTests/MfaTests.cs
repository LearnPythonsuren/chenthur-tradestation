using System.Net;
using System.Net.Http.Json;
using TradeStation.Application.Security;
using TradeStation.Contracts.Auth;
using TradeStation.Testing;

namespace TradeStation.IntegrationTests;

public class MfaTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    private async Task<LoginResponse> PasswordStepAsync(HttpClient client, TestUser user) =>
        await (await client.PostLoginAsync(user.Email, user.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK);

    [Fact]
    public async Task Enrolment_requires_a_valid_code_and_issues_ten_recovery_codes()
    {
        var user = await f.CreateUserAsync();
        var enroll = await (await user.Client.PostAsync("/api/v1/auth/mfa/enroll", null)).ReadAsync<MfaEnrollResponse>(HttpStatusCode.OK);
        Assert.StartsWith("otpauth://totp/", enroll.OtpAuthUri, StringComparison.Ordinal);

        await (await user.Client.PostAsJsonAsync("/api/v1/auth/mfa/enroll/confirm", new MfaConfirmRequest("000000")))
            .ExpectErrorAsync(HttpStatusCode.BadRequest, "MFA_INVALID_CODE");
        var codes = await (await user.Client.PostAsJsonAsync("/api/v1/auth/mfa/enroll/confirm", new MfaConfirmRequest(f.NextTotp(Base32.Decode(enroll.Secret)))))
            .ReadAsync<MfaConfirmResponse>(HttpStatusCode.OK);
        Assert.Equal(10, codes.RecoveryCodes.Count);
        Assert.Equal(10, codes.RecoveryCodes.Distinct().Count());
        Assert.True((await user.Client.GetFromJsonAsync<MeResponse>("/api/v1/auth/me"))!.MfaEnabled);
    }

    [Fact]
    public async Task Login_with_mfa_needs_a_second_step_and_the_challenge_is_not_an_access_token()
    {
        var user = await f.CreateUserAsync();
        var (secret, _) = await f.EnrollMfaAsync(user);
        using var client = f.CreateApiClient();
        var step1 = await PasswordStepAsync(client, user);
        Assert.True(step1.MfaRequired);
        Assert.Null(step1.Tokens);

        client.UseBearer(step1.MfaChallengeToken!);
        await (await client.GetAsync("/api/v1/auth/me")).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
        client.DefaultRequestHeaders.Authorization = null;

        await (await client.PostAsJsonAsync("/api/v1/auth/mfa/verify", new MfaVerifyRequest(step1.MfaChallengeToken!, "123456")))
            .ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_MFA_INVALID");

        var signedIn = await f.LoginWithMfaAsync(user, secret);
        Assert.Contains("mfa", signedIn.Me.AuthMethods);
    }

    [Fact]
    public async Task A_totp_code_cannot_be_replayed()
    {
        var user = await f.CreateUserAsync();
        var (secret, _) = await f.EnrollMfaAsync(user);
        using var client = f.CreateApiClient();
        var code = f.NextTotp(secret);
        var first = await PasswordStepAsync(client, user);
        await (await client.PostAsJsonAsync("/api/v1/auth/mfa/verify", new MfaVerifyRequest(first.MfaChallengeToken!, code, null, TokenDelivery.Body))).ExpectAsync(HttpStatusCode.OK);
        var second = await PasswordStepAsync(client, user);
        await (await client.PostAsJsonAsync("/api/v1/auth/mfa/verify", new MfaVerifyRequest(second.MfaChallengeToken!, code, null, TokenDelivery.Body)))
            .ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_MFA_INVALID");
    }

    [Fact]
    public async Task Recovery_codes_work_once()
    {
        var user = await f.CreateUserAsync();
        var (_, codes) = await f.EnrollMfaAsync(user);
        using var client = f.CreateApiClient();
        var a = await PasswordStepAsync(client, user);
        await (await client.PostAsJsonAsync("/api/v1/auth/mfa/verify", new MfaVerifyRequest(a.MfaChallengeToken!, null, codes[0], TokenDelivery.Body))).ExpectAsync(HttpStatusCode.OK);
        var b = await PasswordStepAsync(client, user);
        await (await client.PostAsJsonAsync("/api/v1/auth/mfa/verify", new MfaVerifyRequest(b.MfaChallengeToken!, null, codes[0], TokenDelivery.Body)))
            .ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_MFA_INVALID");
    }

    [Fact]
    public async Task The_mfa_challenge_expires_after_five_minutes()
    {
        var user = await f.CreateUserAsync();
        var (secret, _) = await f.EnrollMfaAsync(user);
        using var client = f.CreateApiClient();
        var step1 = await PasswordStepAsync(client, user);
        f.Clock.Advance(TimeSpan.FromMinutes(6));
        await (await client.PostAsJsonAsync("/api/v1/auth/mfa/verify", new MfaVerifyRequest(step1.MfaChallengeToken!, f.NextTotp(secret))))
            .ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_MFA_CHALLENGE_INVALID");
    }

    [Fact]
    public async Task Disabling_mfa_requires_password_and_code()
    {
        var user = await f.CreateUserAsync();
        var (secret, _) = await f.EnrollMfaAsync(user);
        var mfaUser = await f.LoginWithMfaAsync(user, secret);

        await (await mfaUser.Client.PostAsJsonAsync("/api/v1/auth/mfa/disable", new MfaDisableRequest("Wrong-Password-1!", f.NextTotp(secret))))
            .ExpectErrorAsync(HttpStatusCode.BadRequest, "MFA_INVALID_CODE"); // one answer for either factor: does not reveal which was wrong
        await (await mfaUser.Client.PostAsJsonAsync("/api/v1/auth/mfa/disable", new MfaDisableRequest(user.Password, f.NextTotp(secret))))
            .ExpectAsync(HttpStatusCode.NoContent);

        using var client = f.CreateApiClient();
        Assert.False((await PasswordStepAsync(client, user)).MfaRequired);
    }
}
