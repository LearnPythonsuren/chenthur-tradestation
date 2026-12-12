using Microsoft.EntityFrameworkCore;
using TradeStation.Application.Abstractions;
using TradeStation.Domain.Licensing;

namespace TradeStation.Application.Licensing;

/// <summary>What the tenant's licence currently allows. Empty when no licence grants access.</summary>
public sealed record Entitlements(
    LicenceStatus? Status,
    string? PlanCode,
    IReadOnlyDictionary<string, bool> Features,
    IReadOnlyDictionary<string, long> Limits)
{
    public static readonly Entitlements None = new(null, null, new Dictionary<string, bool>(), new Dictionary<string, long>());

    public bool Has(string feature) => Features.TryGetValue(feature, out var on) && on;

    public long Limit(string key) => Limits.TryGetValue(key, out var v) ? v : 0;
}

public interface IEntitlementService
{
    Task<Entitlements> GetAsync(Guid tenantId, CancellationToken ct);
}

/// <summary>Resolves entitlements once per request scope.</summary>
public sealed class EntitlementService(IAppDbContext db, TimeProvider clock) : IEntitlementService
{
    private readonly Dictionary<Guid, Entitlements> _cache = [];

    public async Task<Entitlements> GetAsync(Guid tenantId, CancellationToken ct)
    {
        if (_cache.TryGetValue(tenantId, out var cached))
        {
            return cached;
        }

        var now = clock.GetUtcNow();
        var licences = await db.Licences.IgnoreQueryFilters()
            .Include(l => l.Plan)
            .Where(l => l.TenantId == tenantId)
            .ToListAsync(ct);
        var current = CurrentLicenceSelector.Select(licences, now);
        Entitlements result;
        if (current is null)
        {
            result = Entitlements.None;
        }
        else if (!current.GrantsAccess(now))
        {
            result = Entitlements.None with { Status = current.EvaluateStatus(now), PlanCode = current.Plan?.Code };
        }
        else
        {
            var plan = current.Plan!;
            var limits = new Dictionary<string, long>(plan.Limits) { [LimitKeys.MaxDevices] = current.MaxDevices };
            result = new Entitlements(
                current.EvaluateStatus(now),
                plan.Code,
                FeatureKeys.All.ToDictionary(k => k, plan.HasFeature),
                limits);
        }

        _cache[tenantId] = result;
        return result;
    }
}

public static class CurrentLicenceSelector
{
    /// <summary>
    /// Picks the licence that governs a tenant: one that grants access beats one that does not,
    /// paid beats trial, then the latest expiry (lifetime last of all), then the newest.
    /// </summary>
    public static Licence? Select(IEnumerable<Licence> licences, DateTimeOffset now) =>
        licences
            .OrderByDescending(l => l.GrantsAccess(now))
            .ThenBy(l => l.IsTrial)
            .ThenByDescending(l => l.ExpiresAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(l => l.CreatedAt)
            .FirstOrDefault();
}
