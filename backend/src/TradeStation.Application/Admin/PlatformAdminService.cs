using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.Licensing;
using TradeStation.Application.Tenancy;
using TradeStation.Contracts.Admin;
using TradeStation.Contracts.Common;
using TradeStation.Contracts.Licensing;
using TradeStation.Contracts.Tenancy;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Common;
using TradeStation.Domain.Identity;
using TradeStation.Domain.Licensing;
using TradeStation.Domain.Tenancy;

namespace TradeStation.Application.Admin;

/// <summary>
/// Platform-owner operations. These are cross-tenant by nature, so every query opts out of the tenant
/// filter explicitly. Licence actions are audited against the affected tenant, so the customer can
/// see what was done to their licence.
/// </summary>
public sealed class PlatformAdminService(
    IAppDbContext db,
    LicenceProvisioning provisioning,
    IAuditLog audit,
    IRequestContext ctx,
    TimeProvider clock,
    IOptions<LicensingOptions> licensing)
{
    public async Task<IReadOnlyList<PlanDto>> ListPlansAsync(CancellationToken ct)
    {
        EnsurePlatformOwner();
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Price).ThenBy(p => p.Code).ToListAsync(ct);
        return plans.Select(ToDto).ToList();
    }

    public async Task<PlanDto> CreatePlanAsync(UpsertPlanRequest request, CancellationToken ct)
    {
        EnsurePlatformOwner();
        var now = clock.GetUtcNow();
        Plan plan;
        try
        {
            plan = new Plan(
                Guid.NewGuid(), request.Code, request.Name, ParseBillingPeriod(request.BillingPeriod), request.Price, request.Currency,
                request.TaxRatePercent, request.PriceIncludesTax, ToDict(request.Features), ToDict(request.Limits), now);
        }
        catch (DomainException ex)
        {
            throw AppException.Validation(ex.Code, ex.Message);
        }

        if (await db.Plans.AnyAsync(p => p.Code == plan.Code, ct))
        {
            throw AppException.Conflict("PLAN_CODE_EXISTS", $"A plan with code {plan.Code} already exists.");
        }

        db.Plans.Add(plan);
        audit.Record(AuditActions.PlanCreated, "plan", plan.Id.ToString(), PlanAuditMetadata(plan));
        await db.SaveChangesAsync(ct);
        return ToDto(plan);
    }

    public async Task<PlanDto> UpdatePlanAsync(Guid planId, UpsertPlanRequest request, CancellationToken ct)
    {
        EnsurePlatformOwner();
        var plan = await db.Plans.SingleOrDefaultAsync(p => p.Id == planId, ct) ?? throw AppException.NotFound("PLAN_NOT_FOUND", "Plan not found.");
        if (Plan.NormalizeCode(request.Code) != plan.Code)
        {
            throw AppException.Validation("PLAN_CODE_IMMUTABLE", "A plan's code cannot be changed.");
        }

        try
        {
            plan.Update(
                request.Name, ParseBillingPeriod(request.BillingPeriod), request.Price, request.Currency, request.TaxRatePercent,
                request.PriceIncludesTax, ToDict(request.Features), ToDict(request.Limits), request.Active, clock.GetUtcNow());
        }
        catch (DomainException ex)
        {
            throw AppException.Validation(ex.Code, ex.Message);
        }

        audit.Record(AuditActions.PlanUpdated, "plan", plan.Id.ToString(), PlanAuditMetadata(plan));
        await db.SaveChangesAsync(ct);
        return ToDto(plan);
    }

    public async Task<PagedResult<AdminTenantDto>> ListTenantsAsync(string? search, int? page, int? pageSize, CancellationToken ct)
    {
        EnsurePlatformOwner();
        var (p, size) = Paging.Normalize(page, pageSize);
        var now = clock.GetUtcNow();
        var query = db.Tenants.IgnoreQueryFilters().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
#pragma warning disable CA1862 // Translated to SQL by EF Core; StringComparison overloads are not translatable.
            query = query.Where(t => t.Name.ToLower().Contains(term)
                || db.TenantUsers.IgnoreQueryFilters().Any(m => m.TenantId == t.Id && db.Users.Any(u => u.Id == m.UserId && u.Email.Contains(term))));
#pragma warning restore CA1862
        }

        var total = await query.CountAsync(ct);
        var tenants = await query.OrderByDescending(t => t.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        var ids = tenants.Select(t => t.Id).ToList();
        var owners = await db.TenantUsers.IgnoreQueryFilters()
            .Where(m => ids.Contains(m.TenantId) && m.Role == TenantRole.TenantOwner)
            .Join(db.Users, m => m.UserId, u => u.Id, (m, u) => new { m.TenantId, u.Email })
            .ToListAsync(ct);
        var licences = await db.Licences.IgnoreQueryFilters().Include(l => l.Plan).Include(l => l.Activations)
            .Where(l => ids.Contains(l.TenantId)).AsNoTracking().ToListAsync(ct);

        var items = tenants.Select(t => new AdminTenantDto(
            t.Id,
            t.Name,
            t.TenantType.ToString(),
            t.DeploymentMode.ToString(),
            t.Status.ToString(),
            owners.FirstOrDefault(o => o.TenantId == t.Id)?.Email ?? string.Empty,
            t.CreatedAt,
            CurrentLicenceSelector.Select(licences.Where(l => l.TenantId == t.Id), now)?.ToDto(now))).ToList();
        return new PagedResult<AdminTenantDto>(items, p, size, total);
    }

    public async Task<IReadOnlyList<LicenceDto>> ListTenantLicencesAsync(Guid tenantId, CancellationToken ct)
    {
        EnsurePlatformOwner();
        var now = clock.GetUtcNow();
        var licences = await db.Licences.IgnoreQueryFilters().Include(l => l.Plan).Include(l => l.Activations)
            .Where(l => l.TenantId == tenantId).OrderByDescending(l => l.CreatedAt).AsNoTracking().ToListAsync(ct);
        return licences.Select(l => l.ToDto(now)).ToList();
    }

    public async Task<IssueLicenceResponse> IssueLicenceAsync(IssueLicenceRequest request, CancellationToken ct)
    {
        EnsurePlatformOwner();
        var now = clock.GetUtcNow();
        if (!await db.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == request.TenantId, ct))
        {
            throw AppException.NotFound("TENANT_NOT_FOUND", "Tenant not found.");
        }

        var code = Plan.NormalizeCode(request.PlanCode);
        var plan = await db.Plans.SingleOrDefaultAsync(p => p.Code == code && p.Active, ct)
            ?? throw AppException.NotFound("PLAN_NOT_FOUND", "Active plan not found.");
        Licence licence;
        string key;
        try
        {
            (licence, key) = provisioning.Create(
                request.TenantId,
                plan,
                request.StartsAt ?? now,
                request.ExpiresAt,
                TimeSpan.FromDays(request.GraceDays ?? licensing.Value.DefaultGraceDays),
                request.MaxDevices,
                request.IsTrial,
                now);
        }
        catch (DomainException ex)
        {
            throw AppException.Validation(ex.Code, ex.Message);
        }

        audit.Record(
            AuditActions.LicenceIssued,
            "licence",
            licence.Id.ToString(),
            new Dictionary<string, string?>
            {
                ["plan"] = plan.Code,
                ["expiresAt"] = licence.ExpiresAt?.ToString("O"),
                ["maxDevices"] = licence.MaxDevices.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["issuedBy"] = ctx.UserId?.ToString(),
            },
            tenantId: request.TenantId);
        await db.SaveChangesAsync(ct);
        return new IssueLicenceResponse(licence.ToDto(now), key);
    }

    public Task<LicenceDto> SuspendLicenceAsync(Guid licenceId, string reason, CancellationToken ct) =>
        MutateLicenceAsync(licenceId, AuditActions.LicenceSuspended, (l, now) => l.Suspend(reason, now), reason, ct);

    public Task<LicenceDto> ReinstateLicenceAsync(Guid licenceId, CancellationToken ct) =>
        MutateLicenceAsync(licenceId, AuditActions.LicenceReinstated, (l, now) => l.Reinstate(now), null, ct);

    public Task<LicenceDto> RevokeLicenceAsync(Guid licenceId, string reason, CancellationToken ct) =>
        MutateLicenceAsync(licenceId, AuditActions.LicenceRevoked, (l, now) => l.Revoke(reason, now), reason, ct);

    public Task<LicenceDto> ExtendLicenceAsync(Guid licenceId, ExtendLicenceRequest request, CancellationToken ct) =>
        MutateLicenceAsync(
            licenceId,
            AuditActions.LicenceExtended,
            (l, now) => l.Extend(request.ExpiresAt, TimeSpan.FromDays(request.GraceDays ?? licensing.Value.DefaultGraceDays), now),
            request.ExpiresAt?.ToString("O") ?? "lifetime",
            ct);

    public async Task<PagedResult<AuditEventDto>> ListAuditEventsAsync(Guid? tenantId, string? actionPrefix, int? page, int? pageSize, CancellationToken ct)
    {
        EnsurePlatformOwner();
        var (p, size) = Paging.Normalize(page, pageSize);
        var query = db.AuditEvents.IgnoreQueryFilters().AsNoTracking();
        if (tenantId is not null)
        {
            query = query.Where(e => e.TenantId == tenantId);
        }

        if (!string.IsNullOrWhiteSpace(actionPrefix))
        {
            var prefix = actionPrefix.Trim();
            query = query.Where(e => e.Action.StartsWith(prefix));
        }

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(e => e.CreatedAt).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AuditEventDto>(items.Select(e => e.ToDto()).ToList(), p, size, total);
    }

    private async Task<LicenceDto> MutateLicenceAsync(
        Guid licenceId, string action, Action<Licence, DateTimeOffset> mutate, string? detail, CancellationToken ct)
    {
        EnsurePlatformOwner();
        var now = clock.GetUtcNow();
        var licence = await db.Licences.IgnoreQueryFilters().Include(l => l.Plan).Include(l => l.Activations)
            .SingleOrDefaultAsync(l => l.Id == licenceId, ct) ?? throw AppException.NotFound("LICENCE_NOT_FOUND", "Licence not found.");
        var before = licence.EvaluateStatus(now);
        try
        {
            mutate(licence, now);
        }
        catch (DomainException ex)
        {
            throw AppException.Conflict(ex.Code, ex.Message);
        }

        audit.Record(
            action,
            "licence",
            licence.Id.ToString(),
            new Dictionary<string, string?> { ["from"] = before.ToString(), ["to"] = licence.Status.ToString(), ["detail"] = detail },
            tenantId: licence.TenantId);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw AppException.Conflict("CONCURRENT_UPDATE", "The licence was changed by another request. Please retry.");
        }

        return licence.ToDto(now);
    }

    private void EnsurePlatformOwner()
    {
        // Endpoint policies already enforce this; the check is repeated so the use case is safe on its own.
        if (ctx.PlatformRole != PlatformRole.PlatformOwner)
        {
            throw AppException.Forbidden("FORBIDDEN", "Platform owner access is required.");
        }
    }

    private static BillingPeriod ParseBillingPeriod(string value) =>
        Enum.TryParse<BillingPeriod>(value, ignoreCase: true, out var bp) && Enum.IsDefined(bp)
            ? bp
            : throw AppException.Validation("VALIDATION_BILLING_PERIOD", "Billing period must be Monthly, Annual or Lifetime.");

    private static Dictionary<string, T> ToDict<T>(IReadOnlyDictionary<string, T>? source) =>
        source is null ? [] : source.ToDictionary(kv => kv.Key, kv => kv.Value);

    private static Dictionary<string, string?> PlanAuditMetadata(Plan p) => new()
    {
        ["code"] = p.Code,
        ["price"] = p.Price.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["currency"] = p.Currency,
        ["billingPeriod"] = p.BillingPeriod.ToString(),
        ["active"] = p.Active.ToString(),
    };

    internal static PlanDto ToDto(Plan p) => new(
        p.Id, p.Code, p.Name, p.BillingPeriod.ToString(), p.Price, p.Currency, p.TaxRatePercent, p.PriceIncludesTax,
        p.Features, p.Limits, p.Active, p.UpdatedAt);
}
