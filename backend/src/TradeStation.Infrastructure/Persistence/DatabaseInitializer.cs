using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.Common;
using TradeStation.Domain.Licensing;

namespace TradeStation.Infrastructure.Persistence;

public sealed class DatabaseInitializer(AppDbContext db, IOptions<LicensingOptions> licensing, TimeProvider clock, ILogger<DatabaseInitializer> logger)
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
}
