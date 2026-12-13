using TradeStation.ServiceDefaults;

await WorkerHost.RunSkeletonAsync(args, "tradestation-execution-worker", "Phase 5 (paper) / Phase 6 (live)", "broker order lifecycle and reconciliation");
