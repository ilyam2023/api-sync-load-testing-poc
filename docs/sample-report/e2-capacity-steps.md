# E2 by-ID saturation, rehearsal on the fake (capacity 12, 500 ms)

| Concurrency | Throughput, req/s | p50, ms | p95, ms | Control p95, ms | Errors |
|---:|---:|---:|---:|---:|---:|
| 1 | 1.93 | 501 | 503 | 502 | 0 |
| 2 | 3.87 | 500 | 502 | 504 | 0 |
| 4 | 7.73 | 500 | 502 | 505 | 0 |
| 8 | 15.47 | 500 | 502 | 502 | 0 |
| 16 | 22.73 | 685 | 730 | 716 | 0 |
| 32 | 22.73 | 1440 | 1464 | 1464 | 0 |

Saturation point: 16 concurrent requests (doubling adds less than 10 % throughput).

Abort criteria reached (watchdog off, fake only): control request 1129 ms is more than 2x its baseline 500 ms.
