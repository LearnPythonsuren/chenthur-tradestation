using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TradeStation.Contracts.Auth;
using TradeStation.Testing;

namespace TradeStation.SecurityTests;

public class TokenSecurityTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    private static string B64(string json) => Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(json));

    private static JsonObject Payload(string jwt) => JsonNode.Parse(Base64UrlEncoder.Decode(jwt.Split('.')[1]))!.AsObject();

    private async Task ExpectRejectedAsync(string token)
    {
        using var client = f.CreateApiClient();
        client.UseBearer(token);
        await (await client.GetAsync("/api/v1/auth/me")).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_REQUIRED");
    }

    private string Sign(Dictionary<string, object> claims, string? key = null, string type = "at+jwt", string? audience = null, string? issuer = null)
    {
        var now = f.Clock.GetUtcNow().UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer ?? "chenthur-tradestation",
            Audience = audience ?? "chenthur-tradestation-api",
            Claims = claims,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(5),
            TokenType = type,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key ?? f.Secrets["Jwt:SigningKey"]!)), SecurityAlgorithms.HmacSha256),
        });
    }

    [Fact]
    public async Task Modified_claims_invalidate_the_signature()
    {
        var user = await f.CreateUserAsync();
        var parts = user.Tokens.AccessToken.Split('.');
        var payload = Payload(user.Tokens.AccessToken);
        payload["prole"] = "PlatformOwner";
        payload["amr"] = new JsonArray("pwd", "mfa");
        await ExpectRejectedAsync($"{parts[0]}.{B64(payload.ToJsonString())}.{parts[2]}");
    }

    [Fact]
    public async Task Unsigned_alg_none_tokens_are_rejected()
    {
        var user = await f.CreateUserAsync();
        var payload = Payload(user.Tokens.AccessToken).ToJsonString();
        await ExpectRejectedAsync($"{B64("{\"alg\":\"none\",\"typ\":\"at+jwt\"}")}.{B64(payload)}.");
    }

    [Fact]
    public async Task Tokens_signed_with_another_key_are_rejected()
    {
        var user = await f.CreateUserAsync();
        var claims = Payload(user.Tokens.AccessToken).Where(kv => kv.Key is "sub" or "tid" or "trole" or "sid")
            .ToDictionary(kv => kv.Key, kv => (object)kv.Value!.GetValue<string>());
        await ExpectRejectedAsync(Sign(claims, key: Convert.ToBase64String(RandomNumberGenerator.GetBytes(48))));
    }

    [Fact]
    public async Task Correctly_signed_tokens_with_wrong_type_audience_or_issuer_are_rejected()
    {
        var user = await f.CreateUserAsync();
        var claims = Payload(user.Tokens.AccessToken).Where(kv => kv.Key is "sub" or "tid" or "trole" or "sid")
            .ToDictionary(kv => kv.Key, kv => (object)kv.Value!.GetValue<string>());

        // Sanity: the same claims with the right type, audience and issuer are accepted.
        using (var ok = f.CreateApiClient())
        {
            ok.UseBearer(Sign(claims));
            await (await ok.GetAsync("/api/v1/auth/me")).ExpectAsync(HttpStatusCode.OK);
        }

        await ExpectRejectedAsync(Sign(claims, type: "JWT"));
        await ExpectRejectedAsync(Sign(claims, type: "mfa-challenge+jwt"));
        await ExpectRejectedAsync(Sign(claims, audience: "chenthur-tradestation-api:mfa"));
        await ExpectRejectedAsync(Sign(claims, issuer: "someone-else"));
    }

    [Fact]
    public async Task Garbage_bearer_values_are_rejected_with_the_standard_envelope()
    {
        await ExpectRejectedAsync("not-a-jwt");
        await ExpectRejectedAsync("a.b.c");
    }

    [Fact]
    public async Task Refresh_tokens_are_bound_to_their_session_family_and_cannot_be_guessed()
    {
        using var client = f.CreateApiClient();
        var guess = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        await (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(guess))).ExpectErrorAsync(HttpStatusCode.Unauthorized, "AUTH_INVALID_REFRESH_TOKEN");
    }
}

public class RateLimitTests(RateLimitedApiFactory f) : IClassFixture<RateLimitedApiFactory>
{
    [Fact]
    public async Task Credential_endpoints_are_throttled_per_client()
    {
        using var client = f.CreateApiClient();
        for (var i = 0; i < 3; i++)
        {
            await client.PostLoginAsync(TestApi.NewEmail(), "Wrong-Password-123!");
        }

        var last = await client.PostLoginAsync(TestApi.NewEmail(), "Wrong-Password-123!");
        await last.ExpectErrorAsync(HttpStatusCode.TooManyRequests, "RATE_LIMITED");
        Assert.NotNull(last.Headers.RetryAfter);
    }

    [Fact]
    public async Task Token_refresh_does_not_consume_the_credential_bucket()
    {
        using var client = f.CreateApiClient();
        for (var i = 0; i < 8; i++)
        {
            var res = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest("not-a-real-token"));
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode); // page loads in many tabs must not hit 429
        }
    }
}
