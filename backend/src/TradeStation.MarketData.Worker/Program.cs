using TradeStation.ServiceDefaults;

await WorkerHost.RunSkeletonAsync(args, "tradestation-marketdata-worker", "Phase 3", "provider sessions, ingestion and normalization");
