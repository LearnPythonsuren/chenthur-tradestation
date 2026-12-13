using TradeStation.Contracts.Licensing;

namespace TradeStation.Contracts.Admin;

public sealed record PlanDto(
    Guid Id,
    string Code,
    string Name,
    string BillingPeriod,
    decimal Price,
    string Currency,
    decimal TaxRatePercent,
    bool PriceIncludesTax,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long> Limits,
    bool Active,
    DateTimeOffset UpdatedAt);

public sealed record UpsertPlanRequest(
    string Code,
    string Name,
    string BillingPeriod,
    decimal Price,
    string Currency,
    decimal TaxRatePercent,
    bool PriceIncludesTax,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long> Limits,
    bool Active = true);

public sealed record AdminTenantDto(
    Guid Id,
    string Name,
    string TenantType,
    string DeploymentMode,
    string Status,
    string OwnerEmail,
    DateTimeOffset CreatedAt,
    LicenceDto? CurrentLicence);

/// <param name="ExpiresAt">Null issues a lifetime licence (only valid for Lifetime plans).</param>
public sealed record IssueLicenceRequest(
    Guid TenantId,
    string PlanCode,
    DateTimeOffset? StartsAt = null,
    DateTimeOffset? ExpiresAt = null,
    int? GraceDays = null,
    int? MaxDevices = null,
    bool IsTrial = false);

/// <param name="LicenceKey">Shown exactly once. Only a hash is stored.</param>
public sealed record IssueLicenceResponse(LicenceDto Licence, string LicenceKey);

public sealed record LicenceReasonRequest(string Reason);

public sealed record ExtendLicenceRequest(DateTimeOffset? ExpiresAt, int? GraceDays = null);
