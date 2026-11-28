# API Sync Load Testing PoC

Proof of concept of a test framework for a **data sync service that replicates a third-party REST API into a
database**. The API publishes no rate limits and gives no overload signal (no 429, no Retry-After), so the
service alone decides how hard it hits the API, and the first to notice an overload are the API's own users.

The PoC shows, in runnable .NET 8 / C# code, how such a service is kept within a safe load and how that is
enforced in CI on every change.

Author: Ilya Molostvov, QA / Test Automation.

## Approach

1. **Test what the server sees.** A fake of the API counts concurrent requests, retries per row and session
   cookies. Tests assert on those counters, not on the client's own logs.
2. **The fake behaves like a real server under load.** A shared pool of slots, a session that runs its
   requests one at a time, response time that grows with queueing, a server timeout, and a request
   cancelled by the client keeping its slot until it completes, as on a real server.
3. **Concurrency is bounded by an explicit limit.** A naive sync reads every changed row in parallel; the tests
   show what that does to the server and that a limit fixes it.
4. **Retries are budgeted and backed off; the attempt timeout is aligned with the server timeout.**
   401 stops the run, 403 on a table marks it not readable and the run continues.
5. **CI asserts on counters and invariants, not on timings.** Timings are judged only on a real test environment.
6. **Capacity is measured with a closed model (NBomber KeepConstant)**, with a control request that stands for
   an interactive user and abort criteria that stop the run. Open-model bursts are applied only to the fake.
   No load tests run against production.

Every key check is shown both **green and red**: the same assertion is run against a seeded defect
(no limit, a short attempt timeout) and must fail. A test that has never been red proves nothing.

## System under test

`src/SyncService.Reference` is a **minimal reference sync** that plays the part of the real service: it reads
the change journal through one cookie session, collapses it to changed rows, and reads each row by ID without
the cookie. Its concurrency limit can be switched off (`ByIdConcurrencyLimit = null`) to reproduce the naive design.

To test a real service, point it at the fake's base URL through configuration and replace
`SyncHarness.SyncNowAsync` with the service's own trigger (for example a management API call followed by
polling the run status). The fake, the counters and every assertion stay as they are.

## Quick start

### Windows

1. Install the .NET 8 SDK: `winget install Microsoft.DotNet.SDK.8`
   (or the installer from https://dotnet.microsoft.com/download/dotnet/8.0).
2. In the repository folder run:

   ```
   dotnet test
   ```

   12 tests, about one minute. Nothing else is needed: no Docker, no database, no network access.

### Visual Studio 2022 (17.8+) or JetBrains Rider (2023.3+)

Open `ApiSyncLoadTesting.sln`, build, and run everything from **Test Explorer** (Visual Studio) or **Unit Tests**
(Rider). Each test writes what the server saw (peak concurrency, retries) to its output.

### Load test (NBomber)

```
dotnet run -c Release --project load/SourceApi.LoadTests
```

About 2.5 minutes. The HTML and Markdown reports and the per-step capacity table go to `reports/nbomber`.
A real report from this PoC is in [`docs/sample-report`](docs/sample-report).

## What each test demonstrates

Scenario IDs (TC, E) refer to the accompanying test design document, which is not part of this repository.

| Test | ID | What it shows |
|---|---|---|
| `Burst_of_10000_changes_never_exceeds_limit` (limits 8 and 32; 1 and 20 tables) | TC-02 | 10,000 changed rows: concurrent by-ID requests at the server never exceed the limit and reach it exactly; every row is read once; the replica matches the reference by row hash; read time is within ±30 % of Little's law, N × R / L. |
| `Limit_check_turns_red_when_the_limit_is_removed` | TC-02, seeded defect | The same assertion fails against the naive design: with no limit, 2,000 changed rows put well over a thousand concurrent requests on the server. |
| `Transient_5xx_is_retried_with_growing_backoff` | TC-06 | Two 503s per row: every row succeeds on the third attempt; the pauses measured at the server are at least the base backoff, then at least twice that. |
| `Retries_stop_at_the_budget_and_the_cursor_stays` | TC-06 | Persistent 500s: exactly `MaxAttempts` requests per row, the run is Failed, the journal cursor does not move. |
| `Attempt_timeout_aligned_with_server_sends_no_zombie_retries` | TC-08 | 20 % of rows answer just under the server timeout, 5 % time out: no retry is sent while the original request is still running at the server. |
| `Short_attempt_timeout_is_caught_as_zombie_retries` | TC-08, seeded defect | The same load with a short attempt timeout: zombie retries appear, and the server sees far more concurrent requests than the client's own limit, because abandoned requests still hold their slots. |
| `Forbidden_table_is_skipped_and_the_run_continues` | TC-17 | 403 on 3 of 10 tables: those tables are marked not readable and get no retries; the run succeeds; the other 7 match the reference. |
| `Revoked_token_mid_run_stops_without_retries` | TC-17 | 401 after 300 requests: no retries, no new requests beyond those already in flight, run Failed with a clear reason, cursor unchanged. |
| `Rejected_credentials_stop_the_run_on_the_first_request` | TC-17 | 401 from the start: one request in total. |
| `By_id_reads_never_send_the_session_cookie` | TC-09 | The fake sets the cookie on every response; journal pages share one session, by-ID reads never send it. |

The NBomber scenario (`load/SourceApi.LoadTests`) is **E2**, the saturation point of by-ID reads: KeepConstant
steps 1, 2, 4, 8, 16, 32 without the cookie, a control request every 2 s (Inject), a watchdog with abort criteria
(any timeout or 5xx, p95 above 3× the single-request baseline, control request above 2× its baseline), and a
per-step capacity table with the saturation point. Without `--target` it is a rehearsal on the fake, run before
every measurement window on a real environment.

### Sample result (rehearsal on the fake: capacity 12, 500 ms per request)

| Concurrency | Throughput, req/s | p50, ms | p95, ms | Control p95, ms |
|---:|---:|---:|---:|---:|
| 1 | 1.93 | 501 | 503 | 502 |
| 2 | 3.87 | 500 | 502 | 504 |
| 4 | 7.73 | 500 | 502 | 505 |
| 8 | 15.47 | 500 | 502 | 502 |
| 16 | 22.73 | 685 | 730 | 716 |
| 32 | 22.73 | 1440 | 1464 | 1464 |

Throughput follows X = C / R until the server saturates at 16; past it only response time grows, and the control
request (an interactive user) slows down with it. With the watchdog on (the default), the run stops at step 32:
the control request is more than 2× its baseline ([`e2-watchdog-rehearsal.md`](docs/sample-report/e2-watchdog-rehearsal.md)).
The table above comes from `--no-watchdog`, which is allowed only against the fake.

Against a real test environment, in an agreed window and with a read-only account:

```
set SOURCE_API_USER=...
set SOURCE_API_KEY=...
dotnet run -c Release --project load/SourceApi.LoadTests -- --target https://<test-environment>/api/ --steps 1,2,4,8,16 --step-seconds 600
```

## Repository layout

```
src/SourceApi.Fake           API fake: ASP.NET Core minimal API on Kestrel, in-process or standalone
src/SyncService.Reference    reference sync used as the system under test
tests/SyncService.Tests      xUnit scenarios; Infrastructure/ holds the harness, reconciliation and baseline checks
load/SourceApi.LoadTests     NBomber E2 scenario, step recorder, watchdog
docs/sample-report           real NBomber report from this PoC
.github/workflows/ci.yml     build and tests on every push and PR; load rehearsal on demand
```

## The API fake

| Area | Behaviour |
|---|---|
| API | `POST /api/select/{table}/{id}` (by ID); `POST /api/select/{table}` with `pageSize` and `pageIndex` in the XML body, up to 1,000 rows per page; the `ChangeLog` journal through the same paged select; `GET /api/health`. XML responses. Credentials in the `X-Api-User` / `X-Api-Key` headers. |
| Capacity | `Capacity` shared slots; a request with the session cookie also waits for its session (one at a time); queueing plus `ServiceTime`; a request past `ServerTimeout` fails; a client-cancelled request holds its slot to the end. |
| Counters | total and by-ID requests, peak in-flight (all and by ID, abandoned requests included), by-ID requests with the cookie, sessions used, retries while the original is alive, mean server time, responses by status, every attempt per row with arrival and completion times. Also at `GET /_fake/stats` for out-of-process use. |
| Faults | ordered rules by request number, table, row or attempt: any status (5xx, 401, 403), server timeout, fixed delay, slowdown factor. |
| Reference data | synthetic rows of realistic widths (60 to 90 columns); the replica is compared with them by a length-prefixed SHA-256 row hash. |
| Time scale | CI defaults scale server time by 1/100: a 60 s timeout becomes 600 ms, so the retry and timeout scenarios keep real-world ratios and run in seconds. `FakeApiOptions.RealisticTimings` uses real timings (500 ms, 60 s). |

Run it standalone, for example to point a service at it:

```
dotnet run --project src/SourceApi.Fake -- --urls http://127.0.0.1:5080 --capacity 8 --rows 10000
```

## Next steps for a full framework

The PoC covers the load-protection core. A full framework adds SQL Server through Testcontainers with Respawn,
the service host in-process with `FakeTimeProvider` and out-of-process for restarts, a circuit breaker,
maintenance windows, and the remaining scenarios.

## Notes

- NBomber is free for personal use; use within an organisation needs a commercial licence. A small generator
  on `Parallel.ForEachAsync` is the fallback.
- Tests run one at a time (`DisableTestParallelization`) so that concurrency counters are not skewed by
  other tests on the same machine.
