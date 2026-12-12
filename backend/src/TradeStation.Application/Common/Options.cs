using TradeStation.Domain.Common;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Common;

public sealed class AuthOptions
{
    public const string Section = "Auth";

    public int AccessTokenMinutes { get; set; } = 10;

    public int RefreshTokenDays { get; set; } = 14;

    public int MfaChallengeMinutes { get; set; } = 5;

    public int MaxFailedAttempts { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;

    public bool RequireVerifiedEmail { get; set; } = true;

    public int EmailVerificationHours { get; set; } = 24;

    public int PasswordResetMinutes { get; set; } = 60;

    public string MfaIssuer { get; set; } = "Chenthur TradeStation";

    public int RecoveryCodeCount { get; set; } = 10;

    public bool NotifyOnNewDevice { get; set; } = true;
}

public sealed class TenancyOptions
{
    public const string Section = "Tenancy";

    public string DefaultTimezone { get; set; } = TimeZones.IndiaStandardTime;

    public DeploymentMode DeploymentMode { get; set; } = DeploymentMode.Cloud;
}

public sealed class LicensingOptions
{
    public const string Section = "Licensing";

    /// <summary>Plan given to new registrations as a trial. Empty disables automatic trials.</summary>
    public string? TrialPlanCode { get; set; } = "PROFESSIONAL";

    public int TrialDays { get; set; } = 14;

    public int DefaultGraceDays { get; set; } = 7;

    /// <summary>How long a local installation may run without reaching the licence service.</summary>
    public int OfflineGraceDays { get; set; } = 7;

    public bool SeedPlansOnStartup { get; set; } = true;

    public List<PlanSeed> SeedPlans { get; set; } = [];
}

public sealed class PlanSeed
{
    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string BillingPeriod { get; set; } = "Monthly";

    public decimal Price { get; set; }

    public string Currency { get; set; } = "INR";

    public decimal TaxRatePercent { get; set; }

    public bool PriceIncludesTax { get; set; }

    public Dictionary<string, bool> Features { get; set; } = [];

    public Dictionary<string, long> Limits { get; set; } = [];
}

public sealed class FrontendOptions
{
    public const string Section = "Frontend";

    public string BaseUrl { get; set; } = "http://localhost:8080";
}

public sealed class AdminOptions
{
    public const string Section = "Admin";

    /// <summary>Platform-admin endpoints require a session that passed MFA.</summary>
    public bool RequireMfa { get; set; } = true;
}
