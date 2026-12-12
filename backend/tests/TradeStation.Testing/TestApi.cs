using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradeStation.Application.Security;
using TradeStation.Contracts.Auth;
using TradeStation.Contracts.Common;
using TradeStation.Domain.Identity;
using TradeStation.Infrastructure.Persistence;
using Xunit;

namespace TradeStation.Testing;

/// <summary>A registered, verified user with a signed-in HTTP client.</summary>
public sealed record TestUser(string Email, string Password, HttpClient Client, TokenResponse Tokens, MeResponse Me)
{
    public byte[]? MfaSecret { get; init; }
}

public static class TestApi
{
    public const string Password = "Correct-Horse-Battery-42";

    public static string NewEmail(string prefix = "user") => $"{prefix}.{Guid.NewGuid():N}@example.test";

    public static async Task RegisterAsync(this ApiFactory f, string email, string password = Password, string? tenantName = null, string? timezone = null)
    {
        using var client = f.CreateApiClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, password, "Test User", tenantName, timezone));
        await res.ExpectAsync(HttpStatusCode.Accepted);
    }

    public static async Task VerifyAsync(this ApiFactory f, string email)
    {
        var token = f.Emails.LatestToken(email, "/verify-email") ?? throw new InvalidOperationException($"No verification e-mail for {email}.");
        using var client = f.CreateApiClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/verify-email", new VerifyEmailRequest(token));
        await res.ExpectAsync(HttpStatusCode.NoContent);
    }

    /// <summary>Password login returning the refresh token in the body (desktop style) unless cookie delivery is requested.</summary>
    public static async Task<HttpResponseMessage> PostLoginAsync(this HttpClient client, string email, string password, string? deviceId = null, string delivery = TokenDelivery.Body) =>
        await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password, deviceId, "Test device", delivery));

    public static async Task<TestUser> CreateUserAsync(this ApiFactory f, string? email = null, string? tenantName = null)
    {
        email ??= NewEmail();
        await f.RegisterAsync(email, Password, tenantName);
        await f.VerifyAsync(email);
        var client = f.CreateApiClient();
        var res = await client.PostLoginAsync(email, Password);
        var login = await res.ReadAsync<LoginResponse>(HttpStatusCode.OK);
        var tokens = login.Tokens ?? throw new InvalidOperationException("Expected tokens.");
        client.UseBearer(tokens.AccessToken);
        var me = await (await client.GetAsync("/api/v1/auth/me")).ReadAsync<MeResponse>(HttpStatusCode.OK);
        return new TestUser(email, Password, client, tokens, me);
    }

    /// <summary>Signs in again (for example after the clock moved past the 10-minute access token lifetime).</summary>
    public static async Task<HttpClient> LoginWithPasswordAsync(this ApiFactory f, TestUser user)
    {
        var client = f.CreateApiClient();
        var login = await (await client.PostLoginAsync(user.Email, user.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK);
        client.UseBearer(login.Tokens!.AccessToken);
        return client;
    }

    public static void UseBearer(this HttpClient client, string accessToken) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

    /// <summary>Advances the clock to the next 30-second step and returns its code, so codes are never replayed.</summary>
    public static string NextTotp(this ApiFactory f, byte[] secret)
    {
        var now = f.Clock.GetUtcNow();
        f.Clock.Advance(TimeSpan.FromSeconds(Totp.PeriodSeconds - (now.ToUnixTimeSeconds() % Totp.PeriodSeconds)));
        return Totp.Compute(secret, Totp.GetStep(f.Clock.GetUtcNow()));
    }

    public static async Task<(byte[] Secret, IReadOnlyList<string> RecoveryCodes)> EnrollMfaAsync(this ApiFactory f, TestUser user)
    {
        var enroll = await (await user.Client.PostAsync("/api/v1/auth/mfa/enroll", null)).ReadAsync<MfaEnrollResponse>(HttpStatusCode.OK);
        var secret = Base32.Decode(enroll.Secret);
        var confirm = await user.Client.PostAsJsonAsync("/api/v1/auth/mfa/enroll/confirm", new MfaConfirmRequest(f.NextTotp(secret)));
        var codes = await confirm.ReadAsync<MfaConfirmResponse>(HttpStatusCode.OK);
        return (secret, codes.RecoveryCodes);
    }

    /// <summary>Full password + TOTP sign-in. Returns a client whose access token carries amr=mfa.</summary>
    public static async Task<TestUser> LoginWithMfaAsync(this ApiFactory f, TestUser user, byte[] secret)
    {
        var client = f.CreateApiClient();
        var login = await (await client.PostLoginAsync(user.Email, user.Password)).ReadAsync<LoginResponse>(HttpStatusCode.OK);
        if (!login.MfaRequired || login.MfaChallengeToken is null)
        {
            throw new InvalidOperationException("Expected an MFA challenge.");
        }

        var verify = await client.PostAsJsonAsync("/api/v1/auth/mfa/verify",
            new MfaVerifyRequest(login.MfaChallengeToken, f.NextTotp(secret), null, TokenDelivery.Body));
        var tokens = (await verify.ReadAsync<LoginResponse>(HttpStatusCode.OK)).Tokens!;
        client.UseBearer(tokens.AccessToken);
        var me = await (await client.GetAsync("/api/v1/auth/me")).ReadAsync<MeResponse>(HttpStatusCode.OK);
        return user with { Client = client, Tokens = tokens, Me = me, MfaSecret = secret };
    }

    /// <summary>Grants PlatformOwner directly in the database (the CLI does the same), enrols MFA and signs in with it.</summary>
    public static async Task<TestUser> CreatePlatformOwnerAsync(this ApiFactory f)
    {
        var user = await f.CreateUserAsync(NewEmail("owner"));
        await f.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var entity = await db.Users.SingleAsync(u => u.Id == user.Me.UserId);
            entity.SetPlatformRole(PlatformRole.PlatformOwner, f.Clock.GetUtcNow());
            return await db.SaveChangesAsync();
        });
        var (secret, _) = await f.EnrollMfaAsync(user);
        return await f.LoginWithMfaAsync(user, secret);
    }

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage res, HttpStatusCode expected)
    {
        await res.ExpectAsync(expected);
        return (await res.Content.ReadFromJsonAsync<T>())!;
    }

    public static async Task ExpectAsync(this HttpResponseMessage res, HttpStatusCode expected)
    {
        if (res.StatusCode != expected)
        {
            var body = await res.Content.ReadAsStringAsync();
            throw new Xunit.Sdk.XunitException($"Expected {(int)expected} {expected} from {res.RequestMessage?.Method} {res.RequestMessage?.RequestUri?.PathAndQuery} but got {(int)res.StatusCode}: {body}");
        }
    }

    /// <summary>Asserts the standard error envelope with the given status and code.</summary>
    public static async Task<ErrorBody> ExpectErrorAsync(this HttpResponseMessage res, HttpStatusCode status, string code)
    {
        var envelope = await res.ReadAsync<ErrorEnvelope>(status);
        Assert.NotNull(envelope.Error);
        Assert.Equal(code, envelope.Error.Code);
        Assert.False(string.IsNullOrWhiteSpace(envelope.Error.Message));
        Assert.False(string.IsNullOrWhiteSpace(envelope.Error.CorrelationId));
        return envelope.Error;
    }
}
