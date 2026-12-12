namespace TradeStation.Contracts.Tenancy;

public sealed record TenantDto(
    Guid Id,
    string Name,
    string TenantType,
    string DeploymentMode,
    string Status,
    string Timezone,
    DateTimeOffset CreatedAt);

public sealed record UpdateTenantRequest(string? Name = null, string? Timezone = null);

public sealed record MemberDto(Guid UserId, string Email, string DisplayName, string Role, string Status, DateTimeOffset JoinedAt);

public sealed record AuditEventDto(
    Guid Id,
    Guid? TenantId,
    Guid? ActorUserId,
    string Action,
    string ResourceType,
    string? ResourceId,
    string CorrelationId,
    IReadOnlyDictionary<string, string?> Metadata,
    DateTimeOffset CreatedAt);
