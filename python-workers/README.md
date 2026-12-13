# Python workers

Empty on purpose. The product spec allows Python only where it has a clear advantage over .NET.
The candidates, to be decided when their phase starts:

| Phase | Possible use | Reason Python might win |
| --- | --- | --- |
| 4 | Options analytics (Greeks, implied volatility surfaces) | Mature numerical libraries |
| 5 | Backtesting research notebooks and strategy prototyping | pandas/NumPy ecosystem familiar to quants |

Any Python worker must follow the same rules as the .NET services: decimal arithmetic for prices,
quantities, fees and P&L (`decimal.Decimal`, never `float`), UTC timestamps, structured logs,
OpenTelemetry, a health endpoint, a non-root container, and no access to broker credentials unless
it is the execution service.
