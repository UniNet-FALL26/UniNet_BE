# Git Insights P1 — full local browser E2E

## Verdict

**LOCAL E2E VERIFIED.** Actual Expo Web browser login, Project Hub, Insights aggregate integration, filters, state handling and responsive layouts PASS against an owned disposable PostgreSQL/API fixture. No Azure/Vercel deployment, Production API/database access, real GitHub account or provider data used. Physical Android/iOS remain NOT VERIFIED.

This supersedes the browser execution blocker recorded in [earlier runtime verification](UNINET_GIT_INSIGHTS_P1_RUNTIME_VERIFICATION_20261202.md). Existing Expo process was reused; no repeat of the previously rejected launch command or wrapper bypass. The [performance result](UNINET_GIT_INSIGHTS_P1_PERFORMANCE_20261202.md) remains separate evidence, not a Production SLA.

Testing crossed midnight Asia/Saigon: browser timestamps are2026-12-02 UTC, report dated2026-12-03 local. Artifact directory retains its UTC-date name.

## Verified local chain

```text
Expo Web localhost:8081
  → current Backend localhost:5247
  → owned PostgreSQL127.0.0.1:55479 / insights_<generated-id>
  → GET /api/projects/{projectId}/git/insights
  → actual Project Hub Git Insights tab
```

- Existing Node/Expo PID21804 identified, Metro `/status`200 and correct FE project root verified. Initial root navigation timed out while the process was busy; subsequent root/bundle responses were200. Did not terminate/restart the user's Expo process.
- Running bundle's Expo virtual ENV explicitly contains `http://localhost:5247/api`; Render/Azure API origins were absent from the inspected bundle. No root/E2E ENV file changed or imported into Azure.
- Backend uses current built P1 code including batching. Only child-process synthetic runtime settings used; workers/App/Sync/Assessor OFF. Connection guard requires127.0.0.1, port55479 and database prefix insights_.
- Docker container `uninet-insights-p1-disposable`, label `uninet.fixture=insights-p1-20261202`, loopback-only port binding verified before use. Existing EF model created only in a fresh generated disposable database; no migration or modification of an existing database schema.
- Real `/api/auth/login` was submitted from browser form using a synthetic account and returned200 from localhost5247. Auth tokens/session values were never inspected or exported by browser scripts. Login is a legitimate synthetic auth write, not an Analytics read.
- After login, the owned API was restarted on the same local port/signing configuration with SELECT-only `insights_reader` fixture role for dashboard verification. No Production restart or configuration change.

## Backend and data correctness

Fresh local HTTP checks:

| Check | Observed |
|---|---|
| Anonymous JWT | 401 |
| Non-project member | 403 |
| Wrong role | 403 |
| Authorized viewer + CORS | 200; allow-origin http://localhost:8081 |
| Main project | 3 commits,8 Pulse events |
| Multi-branch SHA + PR relationship | Original commit counted once; same SHA in another repository is a separate commit |
| Repository filter | Selected association returns1 commit |
| Member filter | Selected verified member returns1 commit,2 Pulse events |
| Week buckets | Monday UTC |
| Empty project | UNAVAILABLE; total null |
| Restricted project | Restricted count1, no repository details, total null |
| Invalid date range | 400 |

Fixture contains commits, PR opened/merged facts, submitted review, issue opened/closed facts, verified identity history and an incomplete evidence version. Pulse: commit3 + PR opened1 + merged1 + review1 + issue opened1 + closed1 =8. One incomplete evidence is excluded. Contributor groups distinguish two resolved members from an unmapped GitHub author; no username inference or Official Score calculation.

Shared-repository project has its own single observed commit. Browser GET and UI show1 there, rather than the main project's3, confirming project visibility separation.

## Actual browser tests

| Scenario | Result |
|---|---|
| Synthetic form login → authenticated session | PASS |
| Project Hub and Insights tab | PASS |
| Commit Timeline | PASS:3 commits; date buckets match fixture |
| Contributor Activity | PASS: Student1, Member1, unmapped GitHub author1 |
| Heatmap | PASS:8 events; clicking Dec1 shows6 events for that day |
| Pulse | PASS: six category rows with expected counts |
| Date filters | PASS: explicit UTC range transmitted and returned |
| Weekly grouping | PASS: API/UI filter sends week, Monday buckets |
| Repository chip/filter | PASS: one commit for selected association |
| Member filter | PASS: one commit/two Pulse events for selected member |
| Insights → Contribution → Insights | PASS: Contribution result panel mounts; returns to Insights, no calculate/publish action |
| Loading | PASS with1200ms delay on the local Insights request; visible named progressbar, then real response |
| Partial | PASS: observed-data warnings, excluded evidence count and non-official-score explanation visible |
| Empty/unavailable | PASS: four unavailable cards; no `0 event quan sát được` output |
| Restricted | PASS: restricted count1, no old repo buttons/names retained |
| Error/recovery | PASS: real400 for overlong range shows alert; correcting filter restores dashboard |
| Desktop viewport | PASS:1440×1100, no document horizontal overflow |
| Mobile web viewport | PASS:390×844, no horizontal overflow; heatmap day interaction works |
| Physical Android/iOS | NOT VERIFIED; no adb/xcrun/device environment found |

Sanitized browser network capture:18 Insights responses (17×200,1×expected400),0 raw activity-page reads,0 non-read business requests after capture began,0 external resource origins observed in the captured document. Captured SignalR negotiate requests are transport setup, not sync or business mutations. Login occurred before this dashboard capture. No request headers, JWTs, SignalR access-token query strings or auth response bodies exported.

Capture file: `D:/uninet/artifacts/insights-local-e2e-20261202/browser-network-summary.json`. Aggregate-only examples and API assertions are in api-example-final.json and api-checks.json in the same directory.

## Directly reproduced bug and minimal fix

Insights appended `UTC` while using host-local `toLocaleString('vi-VN')`. In the real UTC+7 browser,11:00Z sync time displayed18:00. This affected report/freshness display, not API buckets or totals.

Changed only these FE files for the fix:

- [ProjectGitInsightsPanel](../../../UniNet_FE/src/components/projects/insights/ProjectGitInsightsPanel.tsx): explicit `{ timeZone: 'UTC' }` for asOf and last-successful-sync formatting.
- [focused regression](../../../UniNet_FE/tests/git-insights.test.cjs): simulated UTC+7 formatter reproduces the mismatch; RED6 PASS/1 FAIL before fix, GREEN after.

Browser re-verification: displayed17:04:42 UTC exactly matched API17:04:42Z; sync11:00Z displayed11:00. Commits/Pulse remained3/8. No authorization, data collection, persistence or scoring logic changed.

Validation after fix: **60 FE Insights/Contribution tests PASS**,0 failures; scoped ESLint PASS; diff checks PASS. Existing unrelated TypeScript errors were not changed; whole-project TypeScript was not rerun in this runtime task and no new all-green typecheck claim is made.

Other observations retained, not expanded into unrelated fixes:

- Existing React Native Web warnings for shadow props, pointerEvents and useNativeDriver.
- Google login reports unconfigured in this synthetic environment; only email/password login tested.
- Date-range400 UI error is localized but generic; the error state works, and richer Insights-specific copy can be reviewed separately.
- Test harness initially used unsupported URL construction inside remote route callbacks, stalling requests. Removing the broken interception and using supported string predicates resolved this; it was not an application login bug. No source auth workaround introduced.
- Normal screenshot calls reset emulated viewport and produced blank/partial captures. Those are not evidence. Verified screenshots below use direct browser CDP capture; desktop images may be scaled by the embedded pane. Responsive DOM dimensions were asserted separately, then restored to the original pane size.

## Screenshots

- [Desktop filters/coverage](../../../artifacts/insights-local-e2e-20261202/desktop-final.png)
- [Desktop charts](../../../artifacts/insights-local-e2e-20261202/desktop-verified.png)
- [Mobile timeline/contributors](../../../artifacts/insights-local-e2e-20261202/mobile-final.png)
- [Mobile heatmap/Pulse](../../../artifacts/insights-local-e2e-20261202/mobile-verified.png)

All images contain only synthetic fixture data; no login credentials included.

## Synthetic identifiers — no credentials

| Item | ID |
|---|---|
| Student account | b2815429-3c72-4d5d-bb89-e381d4760668 |
| Member account | fe0f3e82-31d5-42cc-87dc-c7f6971fe6d1 |
| Main project | 2fc6f334-16f5-4ee5-a53f-e200217fa4f0 |
| Empty project | db1954e5-b594-4582-84e1-e765c1ac6130 |
| Restricted project | 62f282ba-a8f4-43ee-8c51-029c25b0be25 |
| Shared-repository project | cef0c4a3-094b-4011-b222-40b3fde46cfb |

These records were in the disposable database and have been removed by owned fixture cleanup. They are not Production accounts/projects.

## Database freeze and cleanup

Final live fixture verification: `schemaSame=true`, `gitDataSame=true`, `readOnlyMarkers=25`, `restrictedRole=true`.

Schema fingerprint compares columns/types, constraints and indexes before/after. Git object/version/observation hashes and sync-job counts unchanged throughout UI tests. Synthetic login legitimately wrote auth/session records before switching role; this is not described as zero writes to the entire test database. Analytics requests ran with READ ONLY transaction and SELECT-only role.

No changes to Domain/entities, Infrastructure, mappings, model snapshots, migrations, existing sync/evidence/attribution policy or Contribution V2. Existing uncommitted changes preserved. No commit/push.

Owned API process stopped and generated database dropped; remaining insights_* database count0. Docker test container stopped after checking its ownership label. Original Expo PID21804 left running; its ENV files/settings untouched. Owned test browser page parked, test interception removed, user page not closed. No Production resource used or modified.

## Readiness

Local Web/Backend P1 integration is verified, including the minimal UTC display fix. This is evidence for deployment review, **not authorization to deploy** or a guarantee of Production image/evidence coverage, Azure connectivity or physical mobile behavior. Review current source/credentials/runtime baseline and preserve existing deployment safeguards before any separately approved rollout.

**LOCAL E2E VERIFIED — DATABASE FROZEN — DEPLOYMENT NOT PERFORMED.**
