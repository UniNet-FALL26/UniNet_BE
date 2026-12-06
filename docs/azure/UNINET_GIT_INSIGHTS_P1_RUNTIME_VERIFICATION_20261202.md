# Git Insights P1 runtime E2E verification — 2026-12-02

Follow-up: [full local browser E2E](UNINET_GIT_INSIGHTS_P1_FULL_LOCAL_E2E_20261203.md) reuses the now-running Expo process and resolves the earlier browser blocker. This report preserves the earlier run's evidence; use the follow-up for current local readiness.

## Verdict

**P1 RUNTIME BLOCKED.** Actual Backend/Kestrel HTTP verification and the synthetic PostgreSQL benchmark PASS. Expo Web launch was rejected by automatic tool approval review (`blocked by policy`, no further reason supplied); browser tab/chart/filter/responsive verification could not run. Do not treat prior mocked FE tests as browser E2E evidence. No production deployment is approved or performed here.

## Scope and isolation

- Reused the current P1 implementation and existing test fixture; did not change Analytics business code, sync, evidence, attribution, Contribution V2, Domain, mappings, migrations or indexes.
- Synthetic-only runtime harness outside the repository: `D:/uninet/artifacts/insights-runtime-20261202/harness`. References existing test assembly and creates a new disposable database on the explicitly fixed `127.0.0.1:55479` target. Uses existing EF schema through EnsureCreated ONLY in the new disposable database, never migrations against an existing database.
- Full Backend started from the current Release API DLL on `http://localhost:5247`. Root/E2E ENV files skipped; process-only synthetic connection/JWT configuration, workers/Assessor/App/Sync OFF. No ENV file, Azure/Vercel configuration or real secret changed.
- API connects with the SELECT-only `insights_reader` fixture role. Synthetic JWTs are signed/held internally; no token printed or saved in the report/response example. They are test credentials for real JWT middleware, not evidence of a real user login flow.
- No Production database access, key/PFX/XML access, provider consent, GitHub sync or external provider operation was initiated. No Azure/Vercel write or source deployment.

## Actual Backend runtime

| Check | Result / evidence |
|---|---|
| DI/startup and route | PASS: actual API process served authenticated `GET /api/projects/{id}/git/insights` |
| Missing JWT | HTTP401 |
| Valid signed JWT, non-project member | HTTP403 |
| Valid signed JWT, wrong role | HTTP403 |
| Authorized project member | HTTP200 with aggregate contract |
| Multi-branch commit | Same repo/SHA observed on main and feature counted once |
| PR relationship | Same SHA in pull-request-commits not counted again |
| Same SHA in another repository | Counted as a distinct repository commit; projectA total2 |
| Shared repository, different project evidence | ProjectB total1; projectA's private observations not exposed |
| Verified/unmapped attribution | Contributor response contains separately verified member and null-member attribution; no login inference |
| Empty data | `UNAVAILABLE`, `total:null`, not zero |
| Repository/member/metric filters | PASS: selected association/member returns one authored commit |
| UTC/week | Weekly bucket dates are Monday UTC |
| Unlinked/revoked/access-lost | All three return no repository details and unavailable/null totals |
| Read-only transactions | 18 `SET TRANSACTION READ ONLY` markers observed in actual API EF logs |
| Writes | 0 API SQL write statements observed; SELECT-only role used throughout |
| Data/schema | Before/after schema fingerprint identical; Git objects/versions/observations hashes and sync-job counts identical |
| Hard cap | Actual dataset of10001 observations returns HTTP422, no truncated200 result |
| HTTP cancellation | Client cancelled while PostgreSQL table read was blocked by fixture-owned AccessExclusive lock |
| Actual server deadline | Same blocked read returned HTTP504 after10038 ms; subsequent normal request succeeded after releasing lock |

Controlled401/403/422/504 responses are expected test outcomes, not unexplained500 failures. No unexpected runtime failure required an application source fix.

Schema fingerprint covers columns/types, constraints and index definitions. API SQL logs were parsed in memory for durations/read-only markers/write prefixes; raw log lines and JWTs were not exported. The API role independently prevents table mutations; these checks do not rely solely on matching row counts. Existing immutable snapshots/runs were not mutated; no calculation/publication endpoint called.

Analytics has no GitHub/provider/enqueue dependency, workers are OFF, and sync-job counts stayed unchanged. This is source/call-path plus persistence evidence, not a packet-level audit of all process network traffic; no comprehensive network capture was taken.

## Synthetic benchmark

Dataset: **12 repositories,2160 commit objects,6480 observations,180 contributor IDs**. Distinct authored-commit total2160 and contributor top50+others sum2160 asserted for every request. Six HTTP calls; timings include request handling, JWT validation, query, aggregation, serialization and response read.

| Measurement | Observed |
|---|---|
| HTTP elapsed ms | 528.9,514.3,510.3,491.6,478.0,439.4 |
| HTTP median | 501.0 ms |
| Sum of EF DbCommand logged durations/request | 207,201,215,215,199,204 ms |
| Logged SQL commands/request | 50 |
| Response payload | 12350 bytes |
| API process working set before benchmark | 299008000 bytes /285.2 MiB |
| API process working set after benchmark | 391544832 bytes /373.4 MiB |
| Observed working-set increase | 88.25 MiB |
| Process peak working set | 391544832 bytes |

EF timings are rounded DbCommand execution observations, not PostgreSQL CPU time or EXPLAIN ANALYZE. Working-set growth includes JIT/caches/GC and is NOT a per-request allocation or memory-leak determination. This local single-client benchmark is not a Production/concurrent-load SLA. Per-repository reads currently contribute to the50 commands: network latency and larger repository sets remain scaling risks. No index/schema optimization performed.

The timeout test uses a real lock in this owned disposable database, not a mocked delay. The lock transaction was rolled back. The API and generated disposable database were cleaned up; the owned Docker container was stopped, not other containers.

## Example sanitized response

Abbreviated shape from the real synthetic HTTP response; full non-secret example at `D:/uninet/artifacts/insights-runtime-20261202/api-example.json`:

```json
{
  "timezone": "UTC",
  "coverage": {
    "observations": 4,
    "excludedEvidence": 0,
    "restrictedRepositories": 0,
    "incompleteScopes": 0
  },
  "metrics": {
    "commits": { "status": "PARTIAL", "total": 2 },
    "contributors": { "status": "PARTIAL", "total": 2 },
    "heatmap": { "status": "PARTIAL", "total": 2 },
    "pulse": { "status": "PARTIAL", "total": 2 }
  }
}
```

All histories remain observed/partial; absence of checkpoints does not establish complete GitHub coverage. The larger benchmark intentionally tests aggregation, not a historical completeness claim.

## Frontend runtime blocker

Attempted the normal Expo Web CLI on port8081 with process-only local API URL, dotenv disabled and browser auto-open disabled. Automatic approval review rejected command creation before it ran, with `blocked by policy`. No alternative wrapper, bypass or repeat launch attempted.

| FE runtime check | Status |
|---|---|
| Project Hub Git Insights tab/navigation | BLOCKED |
| Timeline/contributors/heatmap/Pulse in browser | BLOCKED |
| Date/repository/member filter interactions | BLOCKED |
| Loading/empty/partial/unavailable/error screen | BLOCKED |
| Desktop/mobile viewport responsiveness | NOT VERIFIED |
| Android/iOS | NOT VERIFIED; no adb/xcrun CLI found, no device run |
| Actual UI screenshot | NONE; no running FE/browser session established |

Prior P1 mock/unit FE tests remain useful but do not replace these missing runtime checks. Existing unrelated TypeScript errors were not modified.

## Remaining work before Production consideration

1. Resolve permission to run the local Expo command; do not deploy to obtain a test environment. Use dotenv-disabled, process-only local test settings and the disposable API/fixture, never root Production credentials.
2. Run real browser login/session/Project Hub navigation, charts/filters/state checks and screenshots at desktop/narrow widths. If bundling fails in unrelated modules, report it without changing them automatically.
3. Record real browser network requests to ensure only aggregate Insights GET is used; verify no raw evidence fan-out. Check account/project switching clears private results.
4. Review the50 SQL commands/request and benchmark under representative concurrency/latency before a Production performance claim. Database freeze remains in force.
5. Actual Production evidence population/image parity and coverage remain NOT VERIFIED. Local tests do not authorize deployment.

Evidence: `runtime-results.json`, `api-example.json`, `public-fixture.json` and harness source under `D:/uninet/artifacts/insights-runtime-20261202/`. No real credentials, plaintext Production data or protected payloads included.

**P1 RUNTIME BLOCKED — Backend runtime PASS; Frontend runtime pending permitted execution.**
