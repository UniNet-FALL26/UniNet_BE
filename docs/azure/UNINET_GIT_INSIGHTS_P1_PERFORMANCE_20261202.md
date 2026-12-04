# Git Insights P1 — measured performance audit and safe batching

Follow-up: [full local browser E2E](UNINET_GIT_INSIGHTS_P1_FULL_LOCAL_E2E_20261203.md) completes the separately blocked browser verification. Performance measurements below remain the record of this earlier run.

## Result

**PERFORMANCE VERIFIED — DATABASE FROZEN.** OAuth benchmark command count reduced from50 to16 per authenticated HTTP request. Metrics, coverage and authorization outputs match before/after; no Production operation or deployment performed. This does not resolve the separate Expo/browser execution blocker from the [runtime verification](UNINET_GIT_INSIGHTS_P1_RUNTIME_VERIFICATION_20261202.md).

## Root cause: where the commands came from

For the12-repository OAuth dataset, actual EF DbCommand counts match this source-derived breakdown:

| Stage | Before | After |
|---|---:|---:|
| JWT account/session validation | 1 | 1 |
| SET TRANSACTION READ ONLY | 1 | 1 |
| Project viewer authorization: actor/project/membership | 3 | 3 |
| Requested project associations | 1 | 1 |
| Effective project roster | 1 | 1 |
| Redundant creator lookup | 1 | 0 |
| Identity history | 1 | 1 |
| OAuth repository authorization | 12 | 1 |
| Repository names | 12 | 1 |
| Last successful sync | 12 | 1 |
| Evidence IDs, JSON-byte guard, distinct versions, observation metadata, checkpoint coverage | 5 | 5 |
| **Total** | **50** | **16** |

BEGIN/COMMIT use EF transaction APIs and are not counted as these logged DbCommands. Grant/visibility EXISTS subqueries are part of the evidence commands, not extra round trips. There is no SQL loop per contributor: historical attribution is an in-memory pure resolver over the bounded loaded history.

The per-repository block was a confirmed N+1 scaling pattern, not evidence that the previous500ms request was itself a functional error. New focused test first failed against the old service:16 commands for one repository versus49 for12, excluding the JWT middleware command. After batching, command count stays constant across these repository counts. A mixed OAuth/App set can require one additional authorization batch; it is still bounded independently of repository count.

## Minimal implementation change

Only [GitInsightsService](../../UniNet.Application/Services/GitInsightsService.cs) and [focused tests](../../UniNet.Tests/GitInsightsTests.cs) were changed for optimization; this report is the delivery record. Existing P1 files/uncommitted changes were preserved. No Frontend/controller contract change.

1. Keep project viewer validation and project-scoped association selection unchanged.
2. Retain active/not-unlinked candidate predicate; batch OAuth IDs with the same active/non-revoked checks.
3. Batch App association checks with the same grant/repository identity, grant revocation, installation active and VerificationUnknown predicates. Project/request-association IDs explicitly bound the query. Names are loaded only after authorization.
4. Read authorized repository names in one projection and group completed sync jobs by association in one query, preserving repository identity and asOf checks. Missing last-sync remains null.
5. Remove the creator lookup because existing EffectiveMemberIds already unions the creator; keep roster hard-cap/member checks.

The same repeatable-read READ ONLY transaction, visibility/grant predicates, linked/access cutoffs, frozen validation, latest-version/conflict selection, identity policy, SHA dedup, bucket definitions, unknown/null behavior and hard caps remain unchanged. No cache or persistence introduced. No official scoring or sync/evidence writer touched.

## Controlled before/after benchmark

Dataset: **12 repositories /2160 commits /6480 observations /180 contributors**, same physical disposable PostgreSQL database, same IDs and records, same SELECT-only role and fixed date filters. Frozen baseline and optimized API publishes ran sequentially on the same loopback endpoint/configuration. Two warmups then20 serial samples per phase. No builds/tests ran concurrently with this paired sample. Both phases used identical EF timing logs and a synthetic-only local startup hook for allocations.

The initial baseline reproduction also confirmed50 commands, but overlapped a test/build activity and had an outlier. It is retained in the artifacts and is not used for the comparison below. Likewise, the older501ms figure is context, not the denominator for the new improvement percentages.

| Measurement | Before | After | Change |
|---|---:|---:|---:|
| SQL commands/request | 50 | 16 | **−68%** |
| HTTP p50 | 304.37 ms | 231.77 ms | −23.85% |
| HTTP p95 | 516.12 ms | 363.42 ms | −29.59% |
| Sum of EF command times p50 | 136 ms | 99 ms | −27.21% |
| Sum of EF command times p95 | 165 ms | 109 ms | −33.94% |
| Allocated bytes/request p50 | 37588324 | 37064380 | −1.39% |
| Allocated bytes/request p95 | 38450576 | 37918464 | −1.38% |
| Response bytes | 12340–12342 | 12341–12342 | Same content except asOf timestamp formatting |
| Working set before sample | 349872128 bytes | 352636928 bytes | Different fresh-process/JIT state |
| Working set after sample | 479174656 bytes | 479592448 bytes | Essentially unchanged |
| Peak working set | 466.08 MiB | 468.59 MiB | **No memory-usage improvement claimed** |

p95 is nearest-rank over20 samples, not a statistically established Production SLA. Allocations are process-wide GC.GetTotalAllocatedBytes deltas between actual ASP.NET request start/stop events, including logging/concurrent runtime overhead; they are not per-thread allocations or peak retained memory. EF timings are rounded command observations, not database CPU time. This is local single-client testing, not an Azure/concurrency/load test.

All40 normalized benchmark responses have the same SHA-256 after removing only volatile `asOf`:

```text
B126BD909D433AE69F5AFFF3302558A3D91C8C6D7B52DE82CC0B23CFBC3C4A84
```

This comparison includes metric totals, buckets, contributor grouping, repository data, freshness, coverage and limitations. The separate simple correctness-project response also matches after removing only asOf. No incomplete/unknown value was changed into zero.

## Query plans and JSON cost

Representative `EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)` ran under the disposable SELECT-only role for the single-ID and batched OAuth authorization predicate. Existing index `IX_GitHubOAuthConnections_AccountId_ProviderAccountId` was used in this small fixture. Single check execution0.025ms; batched12-ID query0.032ms. No shared blocks dirtied/written or temp I/O in these plans. This supports reducing round trips/command overhead; it does not prove a missing-index issue or explain every evidence query. Full endpoint plans were not collected.

Frozen facts remain hash-validated and deserialized without changing the validator/policy. A separate synchronous micro-probe of2160 distinct versions (Validate, then existing Deserialize) measured46–60ms after the first87ms sample, with14843592 allocated bytes per warm iteration. This is not an isolated production profile or the whole request; it shows why eliminating SQL round trips does not remove most allocations. The double parse/canonicalization and bounded grouping are deliberately unchanged rather than weakening verification or expanding the optimization scope.

Distinct JSON versions are already loaded once, despite multi-branch/job observations. The byte/candidate cap and separate metadata/version passes remain necessary read boundaries; they were not removed to reduce command count. Association/history entity projections could be narrowed further after a separate measured review; no such change was needed here.

## Regression and freeze verification

- Release build/publish PASS; existing unrelated compiler/analyzer warnings remain.
- **108 tests PASS,0 FAIL,0 SKIP**, including32 Insights cases plus existing GitHub/Contribution regressions.
- New command-growth regression was RED before optimization and GREEN after.
- Actual HTTP before/after safety harness on the same DB: anonymous401, wrong role403, non-member403; projectA commits2 and shared-repository projectB commits1; repository/member/week filters PASS.
- Unlink/revoked/access-lost restrictions PASS; historical attribution, external/unmapped handling, multi-branch/PR relationship dedup and same SHA across repositories remain covered.
- Before and after:33 read-only transaction markers,0 SQL write statements; SELECT-only API role. Git object/version/observation hashes and sync-job counts unchanged.
- Before and after schema fingerprints identical: columns/types, constraints, indexes. No Domain/Infrastructure/mapping/migration/model-snapshot changes; no diff on historical attribution, sync worker/processor or Contribution policies.
- Actual10001-observation cap returns422 both phases. Actual blocked PostgreSQL read cancellation PASS; server timeout504 at10041.7ms before and10039.8ms after; normal requests recover after fixture lock release.
- No Production DB/credentials/keys accessed, no Azure/Vercel configuration changes, no deployment. Only synthetic setup records were created in an owned disposable DB. Test DBs were dropped and owned fixture processes/container stopped afterward.

## Evidence and remaining limits

Artifact directory: `D:/uninet/artifacts/insights-perf-20261202r1/` contains paired-before/after JSON, baseline/optimized publishes, representative plans, facts micro-probe, regression TRX and synthetic harness/instrumentation source. No JWTs or real credential values are exported.

Remaining limitations:

-100-repository and10000-observation/history caps unchanged; bounded errors remain explicit.
- Much of allocation/CPU is evidence validation, JSON processing and in-memory aggregation; no broad memory claim.
- Dense identity history, maximum-size facts and concurrent network-latency workloads need additional profiling before a Production SLA. No database expansion/index suggestion is made.
- HTTP p95 from20 local samples is only directional. Production data/image/coverage not examined.
- Browser runtime blocker is separate and remains unresolved; performance PASS is not full P1/Production readiness.

**PERFORMANCE VERIFIED — DATABASE FROZEN. DEPLOYMENT NOT PERFORMED.**
