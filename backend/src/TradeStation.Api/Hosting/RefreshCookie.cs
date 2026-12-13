using TradeStation.Application.Auth;
using TradeStation.Contracts.Auth;

namespace TradeStation.Api.Hosting;

/// <summary>
/// Web clients receive the refresh token in an HttpOnly, SameSite=Strict cookie scoped to the auth
/// path, so page scripts can never read it. Desktop clients ask for body delivery instead.
/// CSRF: the cookie is never sent cross-site (SameSite=Strict) and the endpoints that read it only
/// accept application/json bodies, which cross-origin forms cannot send without a CORS preflight.
/// </summary>
internal static class RefreshCookie
{
    public const string Name = "ts_rt";
    public const string Path = "/api/v1/auth";

    public static string? Read(HttpContext http) => http.Request.Cookies.TryGetValue(Name, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

    public static TokenResponse Deliver(HttpContext http, SessionTokens tokens, string? delivery)
    {
        if (delivery == TokenDelivery.Body)
        {
            return new TokenResponse(tokens.AccessToken, tokens.AccessTokenExpiresAt, tokens.RefreshToken, tokens.RefreshTokenExpiresAt, tokens.SessionId);
        }

        http.Response.Cookies.Append(Name, tokens.RefreshToken, Options(http, tokens.RefreshTokenExpiresAt));
        return new TokenResponse(tokens.AccessToken, tokens.AccessTokenExpiresAt, null, tokens.RefreshTokenExpiresAt, tokens.SessionId);
    }

    public static void Clear(HttpContext http) => http.Response.Cookies.Delete(Name, Options(http, null));

    private static CookieOptions Options(HttpContext http, DateTimeOffset? expires)
    {
        var secure = http.RequestServices.GetRequiredService<IConfiguration>().GetValue("Auth:RefreshCookieSecure", true);
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = SameSiteMode.Strict,
            Path = Path,
            Expires = expires,
            IsEssential = true,
        };
    }
}
