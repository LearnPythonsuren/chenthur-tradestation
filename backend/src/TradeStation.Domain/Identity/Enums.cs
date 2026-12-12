namespace TradeStation.Domain.Identity;

public enum UserStatus
{
    Active = 0,
    Disabled = 1,
}

/// <summary>Platform-wide roles, held by Chenthur staff only. Distinct from tenant roles.</summary>
public enum PlatformRole
{
    None = 0,
    PlatformOwner = 1,
    SupportOperator = 2,
}

public enum UserTokenPurpose
{
    EmailVerification = 0,
    PasswordReset = 1,
}
