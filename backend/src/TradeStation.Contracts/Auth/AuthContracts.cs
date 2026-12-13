namespace TradeStation.Contracts.Auth;

/// <summary>How the refresh token is returned: "cookie" (web, default) or "body" (desktop clients).</summary>
public static class TokenDelivery
{
    public const string Cookie = "cookie";
    public const string Body = "body";
}

public sealed record RegisterRequest(
    string Email,
    string Password,
    string DisplayName,
    string? TenantName = null,
    string? Timezone = null);

public sealed record AcceptedResponse(string Message);

public sealed record LoginRequest(
    string Email,
    string Password,
    string? DeviceId = null,
    string? DeviceName = null,
    string? TokenDelivery = null);

public sealed record LoginResponse(
    bool MfaRequired,
    string? MfaChallengeToken,
    TokenResponse? Tokens);

public sealed record TokenResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string? RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    Guid SessionId);

public sealed record RefreshRequest(string? RefreshToken = null, string? TokenDelivery = null);

public sealed record LogoutRequest(string? RefreshToken = null);

public sealed record VerifyEmailRequest(string Token);

public sealed record ResendVerificationRequest(string Email);

public sealed record ForgotPasswordRequest(string Email);

public sealed record ResetPasswordRequest(string Token, string NewPassword);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record MfaEnrollResponse(string Secret, string OtpAuthUri);

public sealed record MfaConfirmRequest(string Code);

public sealed record MfaConfirmResponse(IReadOnlyList<string> RecoveryCodes);

public sealed record MfaVerifyRequest(
    string ChallengeToken,
    string? Code = null,
    string? RecoveryCode = null,
    string? TokenDelivery = null);

public sealed record MfaDisableRequest(string Password, string Code);

public sealed record SessionDto(
    Guid Id,
    string? DeviceName,
    string? UserAgent,
    DateTimeOffset StartedAt,
    DateTimeOffset LastActiveAt,
    DateTimeOffset ExpiresAt,
    bool Current);

public sealed record MeResponse(
    Guid UserId,
    string Email,
    string DisplayName,
    bool EmailVerified,
    bool MfaEnabled,
    string PlatformRole,
    Guid TenantId,
    string TenantName,
    string TenantRole,
    string Timezone,
    IReadOnlyList<string> AuthMethods);
