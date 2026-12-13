# 0007. Decimal for money and quantities; UTC storage, user timezone display

- Status: Accepted
- Date: 2026-12-12

## Decision

- Prices, quantities, fees, P&L, plan prices and tax rates use `decimal` in C# and `numeric` in
  PostgreSQL. Binary floating point (`double`, `float`) is not used for them.
- JSON carries decimals as JSON numbers produced from `decimal`. The frontend never computes money:
  it formats values it receives and keeps user-entered prices as text until the API validates them.
- Every timestamp is stored and transmitted in UTC (`timestamptz`, ISO 8601 with `Z`). The UI
  formats it in the user's timezone with an explicit IANA zone; Indian market sessions default to
  `Asia/Kolkata`.
- Exchange time and receive time are separate fields wherever market data appears (from Phase 3).
  Receive time is never shown as exchange time.

## Consequences

- Contract tests check that dates are UTC ISO strings and that prices round-trip exactly.
- Phase 4+ charting libraries that need floats get them only at the rendering edge, never in
  calculations that feed orders, risk or P&L.
