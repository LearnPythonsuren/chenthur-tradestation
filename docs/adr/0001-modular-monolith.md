# 0001. Modular monolith API plus separate realtime service and workers

- Status: Accepted
- Date: 2026-12-12

## Context

The product needs identity, tenancy, licensing, provider connections, market data, analytics,
strategies, paper and live trading, and reports. A team of a few engineers must ship it in phases,
in the cloud and on a single trader's PC, from one codebase.

## Decision

- One ASP.NET Core API process (`TradeStation.Api`) hosts every request/response module. Modules are
  separated by project and namespace, not by network: `Domain` (entities and rules, no dependencies),
  `Application` (use cases), `Infrastructure` (EF Core, crypto, e-mail, Redis), `Contracts` (DTOs).
- Long-running and latency-sensitive work runs in separate processes from day one, because their
  scaling and failure behaviour differ from the API's:
  - `TradeStation.Realtime`: SignalR fan-out to browsers.
  - Workers for market data, history, analytics, strategy and execution. In Phase 0/1 they are
    skeletons that expose health endpoints only.
- Shared hosting concerns (structured logs, OpenTelemetry, health checks, forwarded headers,
  security headers, correlation IDs) live in `TradeStation.ServiceDefaults`.

## Consequences

- One deployable for most features, one database migration stream, simple local installs.
- Module boundaries are enforced by project references only; reviews must stop cross-module
  shortcuts. A module can be split into its own service later if its load demands it.
- The execution worker is isolated so that broker credentials and order routing can be locked down
  separately (Phase 6).

## Alternatives considered

- Microservices per module: too much operational weight for local installs and a small team.
- A single process including realtime and workers: a slow analytics job or provider disconnect
  could stall the API.
