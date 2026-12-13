using TradeStation.Api.Hosting;
using TradeStation.Application.Auth;
using TradeStation.Contracts.Auth;

namespace TradeStation.Api.Endpoints;

internal static class AuthEndpoints
{
    public static void MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/auth").WithTags("Authentication");

        g.MapPost("/register", async (RegisterRequest body, AuthService auth, CancellationToken ct) =>
                Results.Accepted(value: await auth.RegisterAsync(body, ct)))
            .AllowAnonymous().RequireRateLimiting(RateLimits.Auth)
            .Produces<AcceptedResponse>(202);

        g.MapPost("/login", async (LoginRequest body, AuthService auth, HttpContext http, CancellationToken ct) =>
            {
                var result = await auth.LoginAsync(body, ct);
                return Results.Ok(new LoginResponse(
                    result.MfaRequired,
                    result.MfaChallengeToken,
                    result.Tokens is null ? null : RefreshCookie.Deliver(http, result.Tokens, body.TokenDelivery)));
            })
            .AllowAnonymous().RequireRateLimiting(RateLimits.Auth)
            .Produces<LoginResponse>();

        g.MapPost("/refresh", async (RefreshRequest body, AuthService auth, HttpContext http, CancellationToken ct) =>
            {
                var fromBody = !string.IsNullOrWhiteSpace(body.RefreshToken);
                try
                {
                    var tokens = await auth.RefreshAsync(fromBody ? body.RefreshToken : RefreshCookie.Read(http), ct);
                    return Results.Ok(RefreshCookie.Deliver(http, tokens, fromBody ? TokenDelivery.Body : body.TokenDelivery));
                }
                catch
                {
                    if (!fromBody)
                    {
                        RefreshCookie.Clear(http);
                    }

                    throw;
                }
            })
            .AllowAnonymous().RequireRateLimiting(RateLimits.Refresh)
            .Produces<TokenResponse>();

        g.MapPost("/logout", async (LogoutRequest? body, AuthService auth, HttpContext http, CancellationToken ct) =>
            {
                await auth.LogoutAsync(body?.RefreshToken ?? RefreshCookie.Read(http), ct);
                RefreshCookie.Clear(http);
                return Results.NoContent();
            })
            .AllowAnonymous();

        g.MapPost("/verify-email", async (VerifyEmailRequest body, AuthService auth, CancellationToken ct) =>
            {
                await auth.VerifyEmailAsync(body.Token, ct);
                return Results.NoContent();
            })
            .AllowAnonymous().RequireRateLimiting(RateLimits.Auth);

        g.MapPost("/resend-verification", async (ResendVerificationRequest body, AuthService auth, CancellationToken ct) =>
                Results.Accepted(value: await auth.ResendVerificationAsync(body.Email, ct)))
            .AllowAnonymous().RequireRateLimiting(RateLimits.Auth);

        g.MapPost("/forgot-password", async (ForgotPasswordRequest body, AuthService auth, CancellationToken ct) =>
                Results.Accepted(value: await auth.ForgotPasswordAsync(body.Email, ct)))
            .AllowAnonymous().RequireRateLimiting(RateLimits.Auth);

        g.MapPost("/reset-password", async (ResetPasswordRequest body, AuthService auth, CancellationToken ct) =>
            {
                await auth.ResetPasswordAsync(body, ct);
                return Results.NoContent();
            })
            .AllowAnonymous().RequireRateLimiting(RateLimits.Auth);

        g.MapPost("/change-password", async (ChangePasswordRequest body, AuthService auth, CancellationToken ct) =>
            {
                await auth.ChangePasswordAsync(body, ct);
                return Results.NoContent();
            })
            .RequireRateLimiting(RateLimits.Auth);

        g.MapGet("/me", (AuthService auth, CancellationToken ct) => auth.GetMeAsync(ct))
            .RequireAuthorization(Policies.TenantMember);

        g.MapGet("/sessions", (AuthService auth, CancellationToken ct) => auth.ListSessionsAsync(ct));

        g.MapDelete("/sessions/{id:guid}", async (Guid id, AuthService auth, CancellationToken ct) =>
        {
            await auth.RevokeSessionAsync(id, ct);
            return Results.NoContent();
        });

        var mfa = g.MapGroup("/mfa");
        mfa.MapPost("/enroll", (MfaService svc, CancellationToken ct) => svc.BeginEnrollmentAsync(ct));
        mfa.MapPost("/enroll/confirm", (MfaConfirmRequest body, MfaService svc, CancellationToken ct) => svc.ConfirmEnrollmentAsync(body.Code, ct));
        mfa.MapPost("/verify", async (MfaVerifyRequest body, MfaService svc, HttpContext http, CancellationToken ct) =>
            {
                var tokens = await svc.VerifyLoginAsync(body, ct);
                return Results.Ok(new LoginResponse(false, null, RefreshCookie.Deliver(http, tokens, body.TokenDelivery)));
            })
            .AllowAnonymous().RequireRateLimiting(RateLimits.Auth)
            .Produces<LoginResponse>();
        mfa.MapPost("/disable", async (MfaDisableRequest body, MfaService svc, CancellationToken ct) =>
            {
                await svc.DisableAsync(body, ct);
                return Results.NoContent();
            })
            .RequireRateLimiting(RateLimits.Auth);
    }
}
