using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Domain.Identity;

namespace TradeStation.Infrastructure.Security;

/// <summary>
/// Short-lived HS256 access tokens, and separate MFA challenge tokens with a different audience and
/// type so that one can never be used as the other.
/// </summary>
public sealed class JwtTokenIssuer(IOptions<JwtOptions> jwt, IOptions<AuthOptions> auth, TimeProvider clock) : ITokenIssuer
{
    public const string ClaimTenant = "tid";
    public const string ClaimTenantRole = "trole";
    public const string ClaimPlatformRole = "prole";
    public const string ClaimSession = "sid";
    public const string ClaimAuthMethods = "amr";
    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };

    public static SymmetricSecurityKey CreateKey(string signingKey)
    {
        var bytes = Encoding.UTF8.GetBytes(signingKey ?? string.Empty);
        if (bytes.Length < 32)
        {
            throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes. Set Jwt__SigningKey to a long random value.");
        }

        return new SymmetricSecurityKey(bytes) { KeyId = "hs-1" };
    }

    public static string MfaAudience(JwtOptions o) => o.Audience + ":mfa";

    public IssuedToken IssueAccessToken(AccessTokenClaims claims)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(auth.Value.AccessTokenMinutes);
        var payload = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = claims.UserId.ToString(),
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
            [ClaimTenant] = claims.TenantId.ToString(),
            [ClaimTenantRole] = claims.TenantRole.ToString(),
            [ClaimSession] = claims.SessionId.ToString(),
            [ClaimAuthMethods] = claims.AuthMethods.ToArray(),
        };
        if (claims.PlatformRole != PlatformRole.None)
        {
            payload[ClaimPlatformRole] = claims.PlatformRole.ToString();
        }

        return new IssuedToken(Create(payload, jwt.Value.Audience, JwtOptions.AccessTokenType, now, expires), expires);
    }

    public IssuedToken IssueMfaChallenge(MfaChallenge challenge)
    {
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(auth.Value.MfaChallengeMinutes);
        var payload = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = challenge.UserId.ToString(),
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString("N"),
            [ClaimTenant] = challenge.TenantId.ToString(),
            ["did"] = challenge.DeviceId,
        };
        if (!string.IsNullOrWhiteSpace(challenge.DeviceName))
        {
            payload["dnm"] = challenge.DeviceName;
        }

        return new IssuedToken(Create(payload, MfaAudience(jwt.Value), JwtOptions.MfaChallengeType, now, expires), expires);
    }

    public async Task<MfaChallenge?> ValidateMfaChallengeAsync(string token)
    {
        var o = jwt.Value;
        var result = await _handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = o.Issuer,
            ValidAudience = MfaAudience(o),
            ValidTypes = [JwtOptions.MfaChallengeType],
            IssuerSigningKey = CreateKey(o.SigningKey),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            LifetimeValidator = (nbf, exp, _, _) => exp is { } e && e > clock.GetUtcNow().UtcDateTime.AddSeconds(-30),
        });
        if (!result.IsValid)
        {
            return null;
        }

        var c = result.ClaimsIdentity;
        return Guid.TryParse(c.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)
               && Guid.TryParse(c.FindFirst(ClaimTenant)?.Value, out var tenantId)
            ? new MfaChallenge(userId, tenantId, c.FindFirst("did")?.Value ?? string.Empty, c.FindFirst("dnm")?.Value)
            : null;
    }

    private string Create(Dictionary<string, object> claims, string audience, string type, DateTimeOffset now, DateTimeOffset expires)
    {
        var o = jwt.Value;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            TokenType = type,
            SigningCredentials = new SigningCredentials(CreateKey(o.SigningKey), SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>Helper used by tests and the realtime service to read our custom claims.</summary>
    public static Guid? ReadGuid(ClaimsPrincipal principal, string type) =>
        Guid.TryParse(principal.FindFirst(type)?.Value, out var g) ? g : null;
}
