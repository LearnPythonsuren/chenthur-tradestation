namespace TradeStation.Application.Auth;

/// <summary>Freshly issued credentials. The API decides whether the refresh token goes in a cookie or the body.</summary>
public sealed record SessionTokens(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    Guid SessionId);

public sealed record LoginResult(bool MfaRequired, string? MfaChallengeToken, SessionTokens? Tokens);

public sealed record DeviceInfo(string? DeviceId, string? DeviceName);
