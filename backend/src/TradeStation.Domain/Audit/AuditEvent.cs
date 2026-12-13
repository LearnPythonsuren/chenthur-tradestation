namespace TradeStation.Domain.Audit;

/// <summary>
/// Append-only record of a security- or business-relevant action. Metadata must never contain
/// secrets, passwords, tokens or raw IP addresses.
/// </summary>
public sealed class AuditEvent
{
    private AuditEvent()
    {
        Action = string.Empty;
        ResourceType = string.Empty;
        CorrelationId = string.Empty;
        Metadata = new Dictionary<string, string?>();
    }

    public AuditEvent(
        Guid id,
        Guid? tenantId,
        Guid? actorUserId,
        string action,
        string resourceType,
        string? resourceId,
        string correlationId,
        string? ipHash,
        IDictionary<string, string?>? metadata,
        DateTimeOffset now)
    {
        Id = id;
        TenantId = tenantId;
        ActorUserId = actorUserId;
        Action = action;
        ResourceType = resourceType;
        ResourceId = resourceId;
        CorrelationId = correlationId;
        IpHash = ipHash;
        Metadata = metadata is null ? new Dictionary<string, string?>() : new Dictionary<string, string?>(metadata);
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid? TenantId { get; private set; }

    public Guid? ActorUserId { get; private set; }

    public string Action { get; private set; }

    public string ResourceType { get; private set; }

    public string? ResourceId { get; private set; }

    public string CorrelationId { get; private set; }

    public string? IpHash { get; private set; }

    public Dictionary<string, string?> Metadata { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}
