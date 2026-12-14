# Phase 3 acceptance report: unified market-data engine

Date: 2026-12-14. Branch `claude/phase-3-market-data` (from `claude/phase-2-provider-connections`).

## Result

The Phase 3 deliverable, *live authorised quotes in the dashboard*, works end to end with the
synthetic **Mock** provider. In a real browser against the Docker stack, a client connects their own
data connection and searches the instruments it is entitled to. They add them to a watchlist and
watch quotes stream into the workspace over a same-origin WebSocket. Every price is labelled
SYNTHETIC, shows its receive time and never shows an invented exchange time. After a disconnect, no
price remains on screen.

**GlobalDataFeeds now has an adapter, but it is marked Unverified.** It was built only from the
vendor's public WebSocket documentation. No test credentials were available, so it has never run
against the live service. The tests run it against a local stand-in server that follows the
documented protocol. That proves the adapter's own behaviour, not compatibility with the real
service (spec §0 rules 8 and 15, §5.4). It is not production-ready until a customer's real key has
been tested and their agreement permits the use. Message shapes, entitlement semantics and the
exchange mapping may need correcting then. See [ADR 0010](../adr/0010-market-data-engine.md) and
[known-limitations.md](../known-limitations.md#data-connections).

## Roadmap items (spec §14, Phase 3)

| Item | Delivered | Evidence |
| --- | --- | --- |
| Instrument master | `instruments`: one row per exchange, segment and canonical symbol, with a stable id. Lists are downloaded from providers that can list instruments, at most every 12 hours, under a lease. `pg_trgm` search. `GET /exchanges`, `/instruments`, `/instruments/search`, `/instruments/{id}` | Integration `Instruments_are_synced_searched_and_scoped_to_the_tenants_own_connections` |
| Provider symbol mappings | `provider_instrument_mappings`: each provider's exchange code, symbol and token, with validity dates. Vanished mappings are closed, never deleted, and an instrument no provider maps is deactivated | Integration `A_symbol_that_vanishes_from_a_provider_list_is_closed_not_deleted`; GDF exchange-code mapping unit tests |
| Normalised event contract | One quote shape for every adapter: decimal prices sent as strings, exchange, provider, receive and publish times kept apart, optional sequence number, quality flags (`Synthetic`, `Delayed`, `NoExchangeTimestamp`, `NoSequenceNumber`, `SequenceGap`) | Unit tests; contract test `Quote_prices_are_strings_so_no_client_parses_them_as_binary_floating_point` |
| One session, multiple pipelines | Each tenant connection has one provider session in the worker. It subscribes the union of what every gateway's clients watch, once per instrument, and re-subscribes after a reconnect | Integration `Client_interest_drives_subscriptions_and_quotes_reach_the_last_quote_endpoint` |
| Redis event distribution | Per-tenant channel `ts:md:t:{tenant}`. Last quote per instrument kept 12 hours. Gateway interest kept per instance with a 45 s TTL | Integration tests use the in-process bus; the Redis path runs in the browser e2e on the full Docker stack |
| WebSocket/SignalR fan-out | `/hubs/market`: `Subscribe` (1–50 ids, refusals with reasons), `Unsubscribe`, `Ping`. SignalR groups are built from the token's tenant. Quotes are conflated and flushed every 200 ms; the buffer is bounded and sends time out | Integration `Hub_streams_quotes_to_the_subscribing_tenant_only`, `Hub_refuses_anonymous_and_oversized_requests`; e2e |
| Stale-data and sequence-gap detection | Pipeline drops duplicates and out-of-order messages, counts gaps and flags the next quote. Feed status (state, last event, stale instruments, gaps) is sent every 5 s or on change. The UI shows GAP, "No update for …" and a per-feed panel | Integration `Sequence_gaps_are_detected_and_reported_on_the_feed_status`; e2e "no false sequence gap" |
| GlobalDataFeeds adapter | `Authenticate`, `GetLimitation`, `GetInstruments`, `SubscribeRealtime`. One session per key, delayed exchanges, public endpoints only. **Unverified** | `GlobalDataFeedsProtocolTests` (unit); `GlobalDataFeedsAdapterTests` (6 tests against a stand-in server); security tests |
| Live quotes in the dashboard | Live watchlist (search, tabs, tiles with bid/ask, range, volume, OI, exchange vs receive time), index strip, stream status panel. Charts, depth and the order ticket say honestly what is not available yet | 23 new frontend tests; browser e2e `market-data.e2e.mjs` (14 checks) |

Spec §5.2–§5.3 checklist:
- Exchange time is never invented ✔: a missing one shows as "No exchange time", and receive time is labelled "Recv".
- Symbols are not assumed globally unique ✔: identity is exchange + segment + symbol, mapped per provider.
- Decimal prices ✔.
- UTC storage, display in the user's timezone ✔.

Spec §7.8 checklist:
- Authenticated hub ✔.
- Per-tenant authorisation ✔.
- Explicit quotas ✔: 200 per client, 50 per call, 500 per data connection.
- Backpressure ✔.
- A tenant's feed is never sent to another tenant ✔.

Spec §7.3 endpoints: the 5 new endpoints are documented in [`openapi.json`](../api/openapi.json),
for 58 operations in total.

## Commands and results

Run on 2026-12-14 in a Linux container (.NET SDK 8.0.428, Node 22, PostgreSQL 16, Redis 7, Docker).

| Command | Result |
| --- | --- |
| `TS_TEST_POSTGRES=… scripts/test-backend.sh` (build with warnings as errors, unit, integration, security, contract, `dotnet format --verify-no-changes`, EF drift) | Pass: 341 tests (179 unit, 67 integration, 42 security, 53 contract; Phase 2 had 266). Format clean. *No changes have been made to the model since the last migration* |
| `cd frontend && npm run format:check && npm run lint && npm run typecheck && npm test && npm run build` | Pass: 80 tests in 12 files. Production build: 469 kB main JS (140 kB gzip), plus the SignalR client loaded on demand (62 kB) |
| `docker build` api, realtime, marketdata-worker, web; `docker compose up -d` on the existing volume | Pass: `migrate` applied `20261213123758_MarketDataEngine`; all 11 services `healthy` |
| `cd tests/e2e && npm test` | Pass: 38 checks run back to back: auth flow 11, realtime hub 3, data connections 10, market data 14 |
| API in Development, `curl /swagger/v1/swagger.json` → `docs/api/openapi.json` | 58 operations; lines added only, none removed |
| gitleaks 8.30.1 with `.gitleaks.toml` on every changed file and on the git history | No leaks found |

The market-data integration tests run the real session pipeline, realtime hub and fan-out in
process. The tests use PostgreSQL and the in-process message bus, so subscriptions, gaps and tenant
isolation are checked without a vendor or Redis.

## Security checks added

- A quote published for one tenant never reaches another tenant's hub client. Group names come
  from the validated token, never from client input.
- The hub refuses anonymous clients, more than 50 ids per call, and instruments beyond the
  per-client limit (200 by default).
- Search, lookup, quotes and subscriptions reach only instruments in segments the tenant's own
  connections are entitled to. Any other instrument is answered as not found or refused with a
  reason.
- A GlobalDataFeeds endpoint must be `ws://` or `wss://` and must resolve to public addresses only.
  The socket is pinned to the checked addresses, so a customer-entered URL cannot reach internal
  services (SSRF).
- A one-session provider cannot be tested while connected (`TEST_WHILE_CONNECTED`), so a test can
  never knock a live session off.
- Vendor error text is never echoed or logged. Feed notices shown to users are rewritten by the
  platform.
- The browser stores only instrument ids for watchlists. Names and prices always come from the
  server.

## Hardening found by these checks

- **False sequence gaps.** The pipeline tracked sequence numbers for quotes only, so every quote
  after a numbered heartbeat looked like a gap. Sequence checks now run on every message before it
  is dispatched. The integration test and the browser e2e both assert that no GAP is reported.
- **Lost re-subscription in the browser.** An instrument watched again while its unsubscribe was
  still in flight stayed marked as subscribed and never received quotes. Watch changes are now
  batched, and an unsubscribe always clears the mark. A deterministic test holds the unsubscribe
  open to reproduce the case.
- **Bundle size.** The SignalR client pushed the main bundle over 500 kB. It now loads on demand.
- **Untested mapping retirement.** Closing a mapping that vanished from a provider's list was
  implemented but untested. A new integration test checks that it is closed (not deleted) and that its
  instrument is deactivated.
- **A false positive in the secret scan.** The adapter tests' made-up key was added to the
  documented fixture allowlist.

## Known gaps

See [known-limitations.md](../known-limitations.md). The main ones:

1. **GlobalDataFeeds is unverified.** It needs a customer's real key and confirmation that their
   agreement permits the use. The vendor documents `ws://` (unencrypted) and one session per key,
   and sends no sequence numbers, so gaps cannot be detected for it.
2. **No order book depth, tick history or candles.** Charts need Phase 4. Depth waits for a provider
   feed that supplies it.
3. **Redis pub/sub is fire-and-forget.** A gateway that is down misses quotes until its clients
   resubscribe and get the last quote.
4. **Only the open watchlist tab is subscribed.** Watchlists are saved in the browser, not on the
   server (Phase 4).
5. **Subscription limits are fixed in configuration**, not set per plan.
6. **Exchange and segment selection does not yet narrow subscriptions.** Entitlements are not
   re-checked on a schedule.
7. **No trading of any kind.** Paper trading arrives in Phase 5. Live trading stays off.

## Screenshots

The browser e2e writes `20-workspace-live-quotes.png` when `E2E_SCREENSHOTS` is set. It shows the
workspace with a live watchlist, the index strip and the stream status panel. CI uploads it in the
`e2e-screenshots` artifact.
