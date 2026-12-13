using TradeStation.Application.Abstractions;
using TradeStation.Domain.Audit;

namespace TradeStation.Application.Common;

public interface IAuditLog
{
    /// <summary>
    /// Stages an audit event in the current unit of work, so it commits atomically with the change it
    /// describes. Pass explicit tenant/actor when they differ from the caller (e.g. anonymous sign-in).
    /// Never put secrets or raw personal data in <paramref name="metadata"/>.
    /// </summary>
    void Record(
        string action,
        string resourceType,
        string? resourceId,
        IDictionary<string, string?>? metadata = null,
        Guid? tenantId = null,
        Guid? actorUserId = null);
}

internal sealed class AuditLog(IAppDbContext db, IRequestContext ctx, ISecureHasher hasher, TimeProvider clock) : IAuditLog
{
    public void Record(
        string action,
        string resourceType,
        string? resourceId,
        IDictionary<string, string?>? metadata = null,
        Guid? tenantId = null,
        Guid? actorUserId = null)
    {
        var ipHash = string.IsNullOrEmpty(ctx.IpAddress) ? null : hasher.KeyedHash("ip", ctx.IpAddress);
        db.AuditEvents.Add(new AuditEvent(
            Guid.NewGuid(),
            tenantId ?? ctx.TenantId,
            actorUserId ?? ctx.UserId,
            action,
            resourceType,
            resourceId,
            ctx.CorrelationId,
            ipHash,
            metadata,
            clock.GetUtcNow()));
    }
}
