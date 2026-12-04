# UniNet — Synthetic runner preflight STOP diagnosis

## ROOT CAUSE / evidence boundaries

**Confirmed code/configuration incompatibility; original Cloud Shell traceback not captured.**

A read-only live ARM GET of `uninet-env` during this task returned this sanitized shape:

```
AppLogsConfigurationNull=false
Destination=null
LogAnalyticsConfigurationNull=true
CustomerIdPresent=false
```

The old runner expression was:

```python
environment["properties"].get("appLogsConfiguration", {}).get("logAnalyticsConfiguration", {}).get("customerId")
```

`dict.get(key, {})` does not replace an explicitly present `null`/Python `None`. The final `.get` therefore raises **AttributeError** for the observed live configuration. A fixture using this exact sanitized shape reproduces the exception. The corresponding stage is **PREFLIGHT_LOG_ANALYTICS_DISCOVERY**. The new runner reports **LOG_WORKSPACE_NOT_CONFIGURED_OR_NOT_DIRECT** and does not create anything.

This establishes a concrete defect, and a configuration blocker to the currently implemented persisted-log reader. It does not retroactively recover the exact original traceback: the old generic error could also mask other shape or filesystem exceptions. Original Cloud Shell output alone did not prove the failing line. No claim that logging is globally disabled or logs permanently absent: the directly configured Log Analytics workspace is missing; existing Azure Monitor diagnostic routing has not been established here. No logging configuration/resource change is authorized by this fix.

## Full preflight/error-path review

1. Guard module and reviewed-template loading happen before runner initialization; file errors, JSON errors, schema indexing and fingerprints can fail here. Bootstrap diagnostics now identify guard vs template stage. Payloads and pinned image unchanged.
2. Receipt existence gate occurs before live preflight. Existing receipt still blocks default execution. No receipt removal, alternate receipt location or automatic resume added.
3. Subscription / Production / storage / deployments all precede workspace discovery. Indexing malformed ARM data can raise KeyError/TypeError; type/category reported without raw response or exception message. Production comparison remains fail closed.
4. ARM list pagination previously assumed object/value array; now shape and pagination types checked, while existing target-scope, cycle and page bounds retained. Network errors are never interpreted as absence.
5. Workspace discovery now handles null/missing nested config explicitly. Unsupported/non-direct configuration stops. It does not guess another workspace or create one.
6. Query authorization still requires a real `print Ready=1` result. Null/partial-error/malformed tables or rows are rejected, never interpreted as success.
7. Schema now comes from the existing workspace's read-only **metadata endpoint**. Supports only verified table+column combinations for legacy `ContainerAppConsoleLogs_CL` (`ContainerJobName_s` or `JobName_s`) and resource-specific `ContainerAppConsoleLogs` (`JobName`, no suffix). Missing schema stops before write. No claim of live schema verification: current workspace discovery blocks that step.
8. Job absence still requires explicit `ResourceNotFound`. Existing job/config/executions reconciled; no fallback from a timeout to absence.
9. Exclusive receipt creation is **after all preflight stages**, before deployment. Local open/save/fsync failures can also yield generic errors in the old version. Receipt/write-intent diagnostics now distinguish these cases conservatively.

### Query grouping

The new generated filter is explicitly:

```
job_column == 'uninet-dp-rehearsal' AND
(group_column == execution OR group_column startswith execution + '-')
```

Also restricts container to `synthetic-dp`, uses metadata-selected allowlisted identifiers and validates execution-name syntax. The old two consecutive `where` operators already applied the job filter to both group alternatives; no demonstrated cross-job leakage is attributed to the former query. This change makes grouping explicit and adds actual schema validation. Missing logs still block progression.

## Diagnostics contract

Successful read stages print:

```
PREFLIGHT_SUBSCRIPTION_PASS
PREFLIGHT_PRODUCTION_PASS
PREFLIGHT_STORAGE_PASS
PREFLIGHT_DEPLOYMENTS_PASS
PREFLIGHT_LOG_ANALYTICS_PASS
PREFLIGHT_JOB_RECONCILIATION_PASS
```

Failures print only a structured STOP containing `stage`, `exceptionType`, `category`, `writeMayHaveBeenSubmitted`, `receiptExists`. Exception messages, raw responses/logs, keys, tokens and payloads are not printed. Granular log discovery/authorization/schema stages and mutation/monitoring stages identify location. The submission flag is set immediately before invoking a write subprocess; persisted intent remains conservative if interrupted before a response. No mutation retry loops added.

`--diagnose` is **read-only**: receipt metadata, both named synthetic deployments, competing deployment guard, job/execution count and staged preflight. Does not create a receipt, deploy a template or start an execution. If a receipt exists, it is neither modified nor removed. A parent job 404 is reported as execution resource unavailable, not proof of an empty deleted historical execution record.

## AZURE STATE

- Environment registration: operator-reported **PASS / ReadWrite**. Fresh targeted read this task was transport-blocked, so not independently reverified.
- Job: operator-reported inspect **JOB NOT FOUND**. Fresh targeted read this task transport-blocked; no new absence claim.
- Executions: **NOT RUN by this task**; current history needs Cloud Shell reconciliation.
- Receipt in user's Cloud Shell: **UNKNOWN**. The supplied earlier inspect output does not explicitly establish existence/non-existence. New diagnostic prints it; local machine cannot inspect that filesystem.
- Synthetic deployments `uninet-dp-synthetic-seed-20261127` and `uninet-dp-synthetic-verify-20261127`: fresh explicit ARM **404 DeploymentNotFound** for both.
- Production fresh successful GET: latest/ready **0000003**, workers-off guard PASS, volumes **0**; final health **200**. User's preceding script reported full metadata unchanged. No Production write or secret-value operation in this task.
- All live operations in this task were reads. No job/deployment/start retry, logging change, database/migration, image build/push, key backup access/transfer, CORS or worker change.

## Local changes / checks

- [Runner](../../scripts/azure/cloud-shell-run-dp-rehearsal.py): nullable configuration handling, staged safe diagnostics, metadata-selected log schemas, grouped filter, validated response shapes, extended read-only inspect/diagnose.
- [Tests](../../scripts/azure/test_cloud_shell_dp_rehearsal.py): original 12 tests retained plus 12 diagnostic/preflight tests.
- README/result documentation updated. Registration helper unchanged. Reviewed seed/verify payloads and pinned image unchanged.
- **24 PASS / 0 FAIL / 0 SKIP**, offline fixtures only, counted once from final suite run. Python syntax and template fingerprint/scope checks PASS; `git diff --check` PASS (existing LF/CRLF warnings only).
- Fixture null config reproduces original AttributeError; new behavior has safe stage/category and no receipt/write. Tests cover malformed/partial query, both log schemas/grouping, ARM pages, diagnostic redaction, existing receipt, uncertain write, no-deploy diagnostics, seed/B ordering and existing safety tests. This is not live Azure A/B acceptance.

## New bundle and exact next operation

Bundle `cloud-shell-dp-rehearsal-diagnostics-20261127.zip` contains exactly the two scripts and unchanged two reviewed templates. Upload via Cloud Shell. Extract into the **same existing directory** so any existing receipt remains visible:

```bash
python3 -m zipfile -e "$HOME/cloud-shell-dp-rehearsal-diagnostics-20261127.zip" "$HOME/uninet-dp-rehearsal"
python3 "$HOME/uninet-dp-rehearsal/cloud-shell-run-dp-rehearsal.py" --diagnose
```

**Do not run the default writer yet.** Send the safe stage/STOP and receipt/deployment/job summaries. Do not clear a receipt or use a new folder to bypass it. If the current null logging configuration persists, expect discovery STOP; that is an honest unresolved logging-evidence prerequisite, not a reason to weaken the logs gate.

Conditions before proposing a new default run: explicit no receipt; job absent; both named synthetic deployments absent; no competing operation; storage/Production guards PASS; working query authorization and actual supported schema; diagnostic `freshRunGatesPass=true`. Existing/uncertain write intent means reconciliation only. No automatic START/SEED retry. Any need for new logging storage/resources or Production environment changes requires a separate decision/approval; do not create them here.

References: [nullable/non-direct logging contract](https://learn.microsoft.com/en-us/rest/api/resource-manager/containerapps/managed-environments/get?view=rest-resource-manager-containerapps-2024-03-01), [workspace metadata API](https://learn.microsoft.com/en-us/rest/api/logsquery/metadata/get?view=rest-logsquery-v1), [resource-specific console schema](https://learn.microsoft.com/en-us/azure/azure-monitor/reference/tables/containerappconsolelogs), [legacy/resource-specific migration](https://learn.microsoft.com/en-us/azure/container-apps/migrate-logs-azure-monitor).
