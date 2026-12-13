# Seed data

There are no seed scripts on purpose.

- Subscription plans (Starter, Professional, Ultimate) are seeded by the API from configuration
  (`Licensing:SeedPlans` in `backend/src/TradeStation.Api/appsettings.json`) when the `migrate`
  command runs. Prices and features are edited there or later in the admin Plans screen.
- No customer, market, exchange-calendar or symbol data is seeded. Market reference data comes from
  each customer's own authorised provider from Phase 2 onwards; nothing here may contain real
  customer data.

Schema changes live in `backend/src/TradeStation.Infrastructure/Persistence/Migrations` (EF Core).
`database/migrations` holds the equivalent SQL script for DBAs who review or apply changes by hand;
regenerate it with:

```bash
cd backend
dotnet ef migrations script --idempotent -p src/TradeStation.Infrastructure -s src/TradeStation.Api \
  -o ../database/migrations/<number>_<name>.sql
```
