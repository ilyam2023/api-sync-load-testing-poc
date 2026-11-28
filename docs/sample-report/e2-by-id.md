> test info



test suite: `Source API capacity`

test name: `E2 by-ID saturation, rehearsal on the fake (capacity 12, 500 ms)`

session id: `2026-11-28_20-54-17_2e6b0346`

> scenario stats



scenario: `by_id_Customer`

  - duration: `00:02:18`

load simulations:

  - `keep_constant`, copies: `1`, during: `00:00:20`

  - `pause`, during: `00:00:03`

  - `keep_constant`, copies: `2`, during: `00:00:20`

  - `pause`, during: `00:00:03`

  - `keep_constant`, copies: `4`, during: `00:00:20`

  - `pause`, during: `00:00:03`

  - `keep_constant`, copies: `8`, during: `00:00:20`

  - `pause`, during: `00:00:03`

  - `keep_constant`, copies: `16`, during: `00:00:20`

  - `pause`, during: `00:00:03`

  - `keep_constant`, copies: `32`, during: `00:00:20`

  - `pause`, during: `00:00:03`

|scenario and steps|ok stats|
|---|---|
|scenario name|`by_id_Customer`|
|requests|total = `1557`, ok = `1557`, fail = `0`|
|RPS (req/sec)|total = `12.98`/s, ok = `12.98`/s, fail = `0`/s|
|latency (ms)|min = `497.31`, mean = `811.12`, max = `1471.79`, StdDev = `372.21`|
|latency percentile (ms)|p50 = `664.06`, p75 = `1150.97`, p95 = `1457.15`, p99 = `1467.39`|
|data transfer (KB)|min = `1.953`, mean = `2.096`, max = `2.105`, throughput = `27.198` KB/s, total = `3.187` MB|


> status codes for scenario: `by_id_Customer`



|status code|count|message|
|---|---|---|
|200|1557||


> scenario stats



scenario: `control_health`

  - duration: `00:02:18`

load simulations:

  - `inject`, rate: `1`, interval: `00:00:02`, during: `00:02:18`

|scenario and steps|ok stats|
|---|---|
|scenario name|`control_health`|
|requests|total = `69`, ok = `69`, fail = `0`|
|RPS (req/sec)|total = `0.5`/s, ok = `0.5`/s, fail = `0`/s|
|latency (ms)|min = `497.79`, mean = `639.07`, max = `1464.29`, StdDev = `274.74`|
|latency percentile (ms)|p50 = `501.5`, p75 = `634.88`, p95 = `1432.58`, p99 = `1438.72`|
|data transfer (KB)|min = `0.037`, mean = `0.037`, max = `0.037`, throughput = `0.019` KB/s, total = `0.003` MB|


> status codes for scenario: `control_health`



|status code|count|message|
|---|---|---|
|200|69||


