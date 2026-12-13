using TradeStation.ServiceDefaults;

await WorkerHost.RunSkeletonAsync(args, "tradestation-history-worker", "Phase 4", "candle aggregation and historical persistence");
