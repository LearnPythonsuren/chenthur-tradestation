# 0010. Unified market-data engine: shared instrument master, per-tenant fan-out and the GlobalDataFeeds adapter

- Status: Accepted
- Date: 2026-12-14

## Context

Phase 3 (spec §14) asks for an instrument master, provider symbol mappings, a normalised event
contract, one provider session feeding several consumers, Redis distribution, WebSocket fan-out,
stale-data and sequence-gap detection, and live authorised quotes in the workspace. Spec §5.2–§5.4,
§7.8 and §11 add the rules: exchange time is never invented; symbols and tokens are not globally
unique; realtime clients are authenticated, authorised per tenant and given explicit quotas; one
tenant's feed is never sent to another. GlobalDataFeeds comes first, built only from the vendor's
documentation and marked unverified until tested with real credentials.

## Decision

1. **One instrument master, scoped by entitlement.** `instruments` holds one row per
   (exchange, segment, canonical symbol) with a stable UUID. `provider_instrument_mappings` maps each
   provider's own exchange code, symbol and token to it, with validity dates; vanished mappings are
   closed, never deleted. The master is shared reference data, but every read is scoped: search,
   lookup, quotes and subscriptions only reach instruments in segments the tenant's own data
   connections are entitled to *and* that a provider the tenant uses maps. Search uses `pg_trgm`.
2. **Instrument lists come from the providers.** A session that can list instruments refreshes the
   lists it is entitled to after it connects, at most every 12 hours, under a lease row so one
   session in the deployment downloads each list.
3. **Normalised quotes.** Every adapter emits the same quote payload: decimal prices and
   quantities (strings on the wire), the provider's exchange timestamp when it sends one, the
   provider timestamp, the platform's receive time and publish time, an optional sequence number and
   quality flags (`Synthetic`, `Delayed`, `NoExchangeTimestamp`, `NoSequenceNumber`, `SequenceGap`).
   A missing exchange time stays null and is shown as "No exchange time"; the receive time is
   labelled as such.
4. **Demand-driven subscriptions.** Realtime gateways publish the set of (connection, instrument)
   pairs their clients watch to Redis, per gateway instance with a 45-second TTL. The worker that
   holds the provider session subscribes the union, within per-connection limits, and re-sends it
   after every reconnect. Nothing is subscribed that nobody watches.
5. **Per-tenant distribution.** The session pipeline checks each message (duplicates and
   out-of-order sequence numbers dropped, gaps counted and flagged), keeps the last quote per
   instrument in Redis, and publishes to the channel `ts:md:t:{tenant}`. A gateway forwards a quote
   only to the SignalR group `q:{tenant}:{connection}:{instrument}`; group names are built from the
   validated token's tenant, never from client input. Feed status (state, last event, stale
   instruments, gaps, a rewritten provider notice) goes to the tenant's own group every 5 seconds or
   on change.
6. **Realtime hub contract.** `/hubs/market` needs a tenant member's access token. `Subscribe`
   takes 1–50 instrument ids and answers with accepted ids, last-known quotes and per-instrument
   refusals (`LICENCE_REQUIRED`, `NOT_ENTITLED`, `NO_ACTIVE_CONNECTION`, `NOT_OFFERED_BY_PROVIDER`,
   `INSTRUMENT_NOT_FOUND`, `SUBSCRIPTION_LIMIT`); a client may watch 200 instruments. `Unsubscribe`
   and `Ping` complete the set. Quotes are conflated per instrument and flushed every 200 ms with a
   send timeout, and the pending buffer is bounded, so a slow client cannot grow server memory.
   The browser re-subscribes after every reconnect.
7. **GlobalDataFeeds adapter, marked Unverified.** Built from the vendor's public WebSocket API
   documentation: `Authenticate`, `GetLimitation` (entitlements, expiry, delayed exchanges),
   `GetInstruments` and `SubscribeRealtime`. The documented exchange codes are mapped to canonical
   exchange/segment pairs (`NSE`→NSE/CASH, `NFO`→NSE/FO, `CDS`→NSE/CDS, `NSE_IDX`→NSE/INDEX,
   `BSE`→BSE/CASH, `BFO`→BSE/FO, `MCX`→MCX/COMMODITY, `NCDEX`→NCDEX/COMMODITY); this mapping is our
   interpretation. `LastTradeTime` is used as the exchange time and `ServerTime` as the provider time;
   the feed has no sequence numbers. Because a key allows one session, a test while connected is
   refused (`TEST_WHILE_CONNECTED`) and "key already in use" is not retried. The customer-supplied
   endpoint must be `ws://` or `wss://`, and every address it resolves to must be public (the
   connection is pinned to the checked addresses), so it cannot be pointed at internal services.

## Consequences

- One provider session serves every user and screen of the tenant, and each instrument is
  subscribed once per connection however many people watch it.
- Redis pub/sub is fire-and-forget: a gateway that is down misses quotes, and clients get the last
  quote from Redis when they resubscribe. Nothing is persisted as tick history yet (Phase 4).
- Interest expires 45 seconds after a gateway dies, so its subscriptions stop without manual
  clean-up; a gateway restart briefly re-subscribes.
- Two connections that use the same GlobalDataFeeds key will knock each other off (the vendor
  allows one session per key). The UI says so; the platform cannot detect it before connecting.
- GlobalDataFeeds documents `ws://`, so keys and data may travel unencrypted. The adapter warns
  in the form and in test results; `MarketData:GlobalDataFeeds:RequireEncryptedEndpoint` refuses
  `ws://` where policy demands it.
- Until GlobalDataFeeds is tested with a customer's real credentials, message shapes, entitlement
  semantics and the exchange mapping are unverified (spec §0 rule 8). The Mock provider exercises
  every other part of the path end to end.
