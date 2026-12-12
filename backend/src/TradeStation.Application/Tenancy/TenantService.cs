using Microsoft.EntityFrameworkCore;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Tenancy;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Common;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Tenancy;

public sealed class TenantService(IAppDbContext db, IAuditLog audit, IRequestContext ctx, TimeProvider clock)
{
    public async Task<TenantDto> GetCurrentAsync(CancellationToken ct)
    {
        var tenantId = ctx.RequireTenantId();
        var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw AppException.NotFound("TENANT_NOT_FOUND", "Workspace not found.");
        return ToDto(tenant);
    }

    public async Task<TenantDto> UpdateAsync(UpdateTenantRequest request, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanManageTenant);
        var tenantId = ctx.RequireTenantId();
        var now = clock.GetUtcNow();
        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        var changes = new Dictionary<string, string?>();
        try
        {
            if (request.Name is not null && request.Name.Trim() != tenant.Name)
            {
                tenant.Rename(request.Name, now);
                changes["name"] = tenant.Name;
            }

            if (request.Timezone is not null && request.Timezone != tenant.Timezone)
            {
                tenant.ChangeTimezone(request.Timezone, now);
                changes["timezone"] = tenant.Timezone;
            }
        }
        catch (DomainException ex)
        {
            throw AppException.Validation(ex.Code, ex.Message);
        }

        if (changes.Count > 0)
        {
            audit.Record(AuditActions.TenantUpdated, "tenant", tenant.Id.ToString(), changes);
            await db.SaveChangesAsync(ct);
        }

        return ToDto(tenant);
    }

    public async Task<IReadOnlyList<MemberDto>> ListMembersAsync(CancellationToken ct)
    {
        ctx.RequireTenantId();
        return await db.TenantUsers
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m, u })
            .OrderBy(x => x.m.CreatedAt)
            .Select(x => new MemberDto(x.u.Id, x.u.Email, x.u.DisplayName, x.m.Role.ToString(), x.m.Status.ToString(), x.m.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<PagedResult<AuditEventDto>> ListAuditEventsAsync(int? page, int? pageSize, CancellationToken ct)
    {
        ctx.RequireTenantPermission(TenantPermissions.CanViewAudit);
        ctx.RequireTenantId();
        var (p, size) = Paging.Normalize(page, pageSize);
        var query = db.AuditEvents.AsNoTracking();
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(e => e.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AuditEventDto>(items.Select(e => e.ToDto()).ToList(), p, size, total);
    }

    internal static TenantDto ToDto(Tenant t) =>
        new(t.Id, t.Name, t.TenantType.ToString(), t.DeploymentMode.ToString(), t.Status.ToString(), t.Timezone, t.CreatedAt);
}

public static class AuditMapping
{
    public static AuditEventDto ToDto(this AuditEvent e) =>
        new(e.Id, e.TenantId, e.ActorUserId, e.Action, e.ResourceType, e.ResourceId, e.CorrelationId, e.Metadata, e.CreatedAt);
}
