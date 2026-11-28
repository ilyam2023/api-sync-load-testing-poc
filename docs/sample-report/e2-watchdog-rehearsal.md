# E2 by-ID saturation, rehearsal on the fake (capacity 12, 500 ms)

| Concurrency | Throughput, req/s | p50, ms | p95, ms | Control p95, ms | Errors |
|---:|---:|---:|---:|---:|---:|
| 1 | 1.93 | 500 | 503 | 503 | 0 |
| 2 | 3.87 | 500 | 502 | 503 | 0 |
| 4 | 7.73 | 500 | 502 | 503 | 0 |
| 8 | 15.47 | 500 | 502 | 502 | 0 |
| 16 | 22.73 | 683 | 733 | 713 | 0 |

No saturation within the measured steps.

Stopped by the watchdog: control request 1138 ms is more than 2x its baseline 502 ms.
