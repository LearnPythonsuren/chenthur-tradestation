using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.Abstractions;
using TradeStation.Application.Common;
using TradeStation.Application.MarketData;
using TradeStation.Domain.Audit;
using TradeStation.Domain.Licensing;
using TradeStation.Domain.MarketData;

namespace TradeStation.Infrastructure.Persistence;

public sealed class DatabaseInitializer(
    AppDbContext db,
    IOptions<LicensingOptions> licensing,
    IProviderRegistry providers,
    ProviderCredentialVault vault,
    ISecretProtector protector,
    TimeProvider clock,
    ILogger<DatabaseInitializer> logger)
{
    public async Task MigrateAsync(CancellationToken ct)
    {
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
        if (pending.Count > 0)
        {
            logger.LogInformation("Applying {Count} database migration(s): {Migrations}", pending.Count, string.Join(", ", pending));
        }

        await db.Database.MigrateAsync(ct);
    }

    /// <summary>
    /// Inserts configured plans whose codes do not exist yet. Never overwrites a plan, so prices edited
    /// by the platform owner are not reset on restart.
    /// </summary>
    public async Task SeedPlansAsync(CancellationToken ct)
    {
        if (!licensing.Value.SeedPlansOnStartup)
        {
            return;
        }

        var existing = await db.Plans.Select(p => p.Code).ToListAsync(ct);
        var now = clock.GetUtcNow();
        var added = 0;
        foreach (var seed in licensing.Value.SeedPlans)
        {
            var code = Plan.NormalizeCode(seed.Code);
            if (existing.Contains(code))
            {
                continue;
            }

            db.Plans.Add(new Plan(
                Guid.NewGuid(),
                code,
                seed.Name,
                Enum.Parse<BillingPeriod>(seed.BillingPeriod, ignoreCase: true),
                seed.Price,
                seed.Currency,
                seed.TaxRatePercent,
                seed.PriceIncludesTax,
                seed.Features,
                seed.Limits,
                now));
            added++;
        }

        if (added > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Seeded {Count} plan(s) from configuration", added);
        }
    }

    /// <summary>
    /// Makes the provider catalogue match the adapters in this build: inserts new providers, updates their
    /// description, and disables providers whose adapter is gone or switched off. Connections are never touched.
    /// </summary>
    public async Task SyncProvidersAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rows = await db.Providers.ToDictionaryAsync(p => p.Code, ct);
        var changed = 0;
        foreach (var d in providers.Descriptors)
        {
            var enabled = d.Availability == ProviderAvailability.Available && providers.GetAdapter(d.Code) is not null;
            var schema = JsonSerializer.Serialize(new { d.Description, d.AvailabilityNote, d.Environments, d.Fields, d.Capabilities }, MarketDataJson.Options);
            if (rows.TryGetValue(d.Code, out var row))
            {
                changed += row.Update(d.DisplayName, d.Type, d.Availability, d.IsSynthetic, d.DocumentationUrl, schema, enabled, now) ? 1 : 0;
            }
            else
            {
                db.Providers.Add(new Provider(Guid.NewGuid(), d.Code, d.DisplayName, d.Type, d.Availability, d.IsSynthetic, d.DocumentationUrl, schema, enabled, now));
                changed++;
            }
        }

        foreach (var row in rows.Values.Where(r => r.Enabled && providers.Find(r.Code) is null))
        {
            row.Update(row.DisplayName, row.ProviderType, row.Availability, row.IsSynthetic, row.DocumentationUrl, row.ConfigSchema, enabled: false, now);
            changed++;
        }

        if (changed > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Provider catalogue updated ({Count} change(s))", changed);
        }
    }

    /// <summary>
    /// Re-encrypts every stored secret (provider credentials and MFA secrets) under the active key version, so an
    /// old key can be retired. Values already under the active key are left alone. Safe to run repeatedly.
    /// </summary>
    public async Task<int> RewrapSecretsAsync(CancellationToken ct)
    {
        var active = protector.ActiveKeyVersion;
        var count = 0;
        foreach (var c in await db.ProviderConnections.IgnoreQueryFilters().Where(c => c.Credentials.KeyVersion != active).ToListAsync(ct))
        {
            c.RewrapCredentials(vault.Rewrap(c));
            count++;
        }

        foreach (var u in await db.Users.Where(u => (u.MfaSecret != null && u.MfaSecret.KeyVersion != active)
                                                    || (u.MfaPendingSecret != null && u.MfaPendingSecret.KeyVersion != active)).ToListAsync(ct))
        {
            u.RewrapMfaSecrets(value => protector.Protect(protector.Unprotect(value, TradeStation.Application.Auth.MfaService.AssociatedData(u.Id)), TradeStation.Application.Auth.MfaService.AssociatedData(u.Id)));
            count++;
        }

        if (count > 0)
        {
            db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), null, null, AuditActions.SecretsRewrapped, "secrets", null, "cli", null,
                new Dictionary<string, string?> { ["keyVersion"] = active, ["records"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, clock.GetUtcNow()));
            await db.SaveChangesAsync(ct);
        }

        return count;
    }
}
