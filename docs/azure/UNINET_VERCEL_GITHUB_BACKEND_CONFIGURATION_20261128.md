# UniNet Azure Backend → deployed Vercel GitHub configuration

> Latest continuation: [Unblock execution/read-only evidence](UNINET_GITHUB_UNBLOCK_PROGRESS_20261128.md). User now requests **App return to Vercel root**; section 2's earlier App /github/callback proposal is superseded. OAuth return remains /github/callback. Cloud Shell Azure preflight and root App registration checks now PASS; DP replacement safety remains BLOCKED. No runtime update applied.

## 1. Outcome

**BLOCKED — proposed Backend settings prepared; no runtime update or feature activation performed.**

The owner confirms GitHub homepage/callback/webhook registration changes. This report accepts that as owner-provided evidence, not an independent GitHub Settings read. Desired Frontend is now **https://uninet-pearl.vercel.app**; older reports saying no production FE domain are superseded for this task.

Two concrete blockers prevent safely completing the requested enablement:

1. Backend Data Protection restart/compatibility proof remains absent; the current app snapshot has **no volumes/mounts and no GitHub keyring bindings**. Env binding changes create a revision and can replace the ephemeral-ring replica. The user explicitly requires preparing/reporting only when DP is not ready. No safe restart/rollback proof was invented.
2. Public GET **https://uninet-pearl.vercel.app/github/callback returns HTTP 404**, also with trailing slash; `/login` also returns 404 on direct navigation. Returning the browser there cannot currently be certified. The live root loads an Expo bundle whose inspected public asset has no GitHub-flow/callback markers from the local FE implementation. This is evidence of a deployment/route gap, not proof of its root cause.

**Frontend repository, FE environment variables and Vercel deployment were not modified.** They were inspected read-only to resolve the real target-key contract. No GitHub settings, Azure resource, secret, environment binding, image, replica, traffic, database or DP material was changed. No API key was transferred, no consent or webhook test event sent, no scoring/sync run.

## 2. Source contract and actual target keys

[GitHubIntegrationOptions](../../UniNet.Application/Services/GitHubIntegrationOptions.cs#L16) and [GitHubAppOptions](../../UniNet.Application/Services/GitHubAppOptions.cs#L12) bind named dictionaries, not one universal web URL. The request's `returnTarget` must match a configured map key. Source validators permit configured absolute HTTPS targets without userinfo/fragment; Vercel's requested callback satisfies those URI constraints.

Read-only local FE contract:

- [Account OAuth](../../../UniNet_FE/src/utils/github-oauth.ts#L21): explicit EXPO_PUBLIC_GITHUB_OAUTH_RETURN_TARGET override, else web **expoWeb**, native expoNative.
- [App authorization service](../../../UniNet_FE/src/services/project-github.service.ts#L16): explicit EXPO_PUBLIC_GITHUB_APP_RETURN_TARGET override, else **e2e**. Merely configuring App `web` does not support that source-default request.
- [Callback route](../../../UniNet_FE/src/app/github/callback.tsx#L1) exists in local source. [Callback screen](../../../UniNet_FE/src/components/projects/github/GitHubCallbackScreen.tsx#L12) completes account OAuth using persisted flow/account matching; App return shows a notice, with no App completion POST.

Recommended Backend-only map (proposal):

```text
GitHub__ReturnTargets__expoWeb=https://uninet-pearl.vercel.app/github/callback
GitHubApp__ReturnTargets__web=https://uninet-pearl.vercel.app/github/callback
GitHubApp__ReturnTargets__e2e=https://uninet-pearl.vercel.app/github/callback
```

The last entry is an explicit **compatibility key** for the local source fallback, pointing to the same Production HTTPS destination. It does not use E2E credentials, touch E2E files, or route to Swagger. Do not change the FE to eliminate it within this task. The live bundle currently contains none of these GitHub initiation markers, so the actual deployed FE returnTarget request remains **NOT_TESTED**. An arbitrary unknown override must not be wildcard-accepted; inspect the actual request once the feature exists and is safely testable. No signed-in interaction/consent was initiated.

Account OAuth request-time return validation: [GitHubOAuthService](../../UniNet.Application/Services/GitHubOAuthService.cs#L348). App request-time and startup policies both permit this HTTPS Vercel destination: [App service](../../UniNet.Application/Services/GitHubAppAuthorizationService.cs#L113), [deployment validator](../../UniNet.API/Services/GitHubDeploymentReadiness.cs#L16). No callback route or security policy needs to change for these target URIs.

## 3. Proposed before/after environment diff — NOT APPLIED

The current-read app snapshot was collected, but the full Azure sequence failed later with TLS/transport. Therefore values below are **observed snapshot**, not proof that every metadata field remained stable through a completed preflight. Last app snapshot latest/latest-ready: `uninet-backend-api--0000003`.

| Azure variable | Before (observed) | Proposed after | Actual after this task |
|---|---|---|---|
| GitHub__ReturnTargets__expoWeb | MISSING | https://uninet-pearl.vercel.app/github/callback | Unchanged; not deployed |
| GitHubApp__ReturnTargets__web | MISSING | https://uninet-pearl.vercel.app/github/callback | Unchanged; not deployed |
| GitHubApp__ReturnTargets__e2e | MISSING | Same HTTPS Vercel callback as explicit source compatibility alias | Unchanged; not deployed |
| Cors__Origins__0 | MISSING in app template | https://uninet-pearl.vercel.app | Unchanged; not deployed |
| GitHub__CallbackUrl | Correct Azure OAuth callback | **Preserve exactly** | Unchanged |
| GitHubApp__CallbackUrl | Correct Azure App callback | **Preserve exactly** | Unchanged |
| GitHubApp__Enabled | false | Keep false until all gates pass; only then separately enable | false in latest observation |
| GitHubApp__ValidateDeployment | false | Keep false until cryptographic/startup proof | false in latest observation |
| GitHubSync__Enabled | false | **false** | unchanged |
| GitHubSync__ManualEnqueueEnabled / ScopedManual__Enabled | false / false | Preserve false / false | unchanged |
| BackgroundWorkers__Enabled | false | **false** | unchanged |
| UNINET_SKIP_LOCAL_ENV_FILE | true | Preserve true | unchanged |
| DB/JWT/registry references | Existing named refs | Preserve; no value rotation | unchanged by this task |

Preserved callback literals:

```text
https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/oauth/callback
https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/app/authorization/callback
```

App webhook receiver remains:

```text
https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/webhooks/github/app
```

The webhook URL is a controller route/provider setting, **not a discovered required Backend `GitHubApp__WebhookUrl` variable**. Do not invent one or replace either callback with Vercel. App `WebhookSecret` is a separate secret binding.

### CORS preservation

[Program CORS](../../UniNet.API/Program.cs#L249) binds `Cors:Origins`, concatenates existing non-E2E source origins and deduplicates; the active Frontend policy permits credentials. `Cors__Origins__0` is the correct hierarchy representation. At the observed template no indexed Cors entries exist, so the minimal proposal is adding index 0, not replacing an array.

Fresh rollout must enumerate all existing indexed entries. If index 0 has since been assigned, preserve it and append the Vercel origin at the next free index; do not overwrite unrelated origins or deploy a full-array replacement. Existing source defaults (including localhost:3000/historical Figma origin) remain unless a separate source/policy change is requested. Do not claim this env addition removes every historical origin. No wildcard is proposed.

## 4. Live public checks

| Check | Result | Meaning |
|---|---|---|
| Azure GET /health | 200 | Existing Backend liveness, not integration readiness |
| OPTIONS Azure /api/auth/login, Origin=https://uninet-pearl.vercel.app | 204; Allow-Origin absent; Allow-Credentials absent | Browser CORS currently **BLOCKED** for the requested origin |
| Vercel GET / | 200 | Public frontend root deployed |
| Vercel GET /github/callback | **404** text/plain | Required direct return route not presently available |
| Vercel GET /github/callback/ | **404** | Not just a missing trailing slash |
| Vercel GET /login | **404** | Broader direct-route/deployment behavior worth reviewing outside this Backend task |
| Root public Expo bundle | 200; 3,323,762 decoded characters | One script asset inspected read-only |
| Azure hostname marker in bundle | Present | Some Azure API configuration exists in public build, not proof all flows use it |
| GitHub markers in that asset | expoWeb/expoNative/githubFlowId/githubAppFlowId/callback/start-route literals all absent | Cannot verify this deployment includes the GitHub UI/source audited locally; split chunks/rewrites/build differences not fully audited |
| OAuth/App Start/Callback/Complete | NOT_TESTED | No authenticated mutation or consent performed |
| Webhook delivery/provider permissions | NOT_TESTED | User-provided registration update accepted; not re-fetched using credentials |

Read-only probes cannot establish the Vercel 404's root cause. Possible deployment/routing differences require its owner to investigate; agent made **no FE edit/deploy**. No temporary Backend return to Swagger, root-page redirect hack or insecure callback bypass was substituted to hide the 404.

## 5. Credentials and feature readiness

Root Backend `.env` presence-only review (no secret values emitted; no E2E source used):

| Input | Root source | Azure binding at observed snapshot | State |
|---|---|---|---|
| GitHub Client ID/Secret | PRESENT / PRESENT | MISSING / MISSING | CONFIGURATION_INCOMPLETE; registration match/provider auth NOT_TESTED this task |
| App AppId/ClientId/ClientSecret | PRESENT | MISSING | NOT_BOUND; App identity not freshly verified using a key |
| App WebhookSecret | PRESENT | MISSING | NOT_BOUND; owner-updated provider value match UNKNOWN |
| App PrivateKeyPath | PRESENT | MISSING | Needs approved Linux secret-file/PEM deployment; local path not copied |
| Explicit App PrivateKeyPem | MISSING root | MISSING | Path alternative exists; no need to ask user to paste a new key merely because inline field absent |
| GitHub KeyRingPath/certificate inputs | Prior local config, no key material read | No bindings or mount in observed app template | BLOCKED pending safe persistence/compatibility |

Named Azure secrets remain the six observed DB/JWT/registry/Cloudinary entries; no GitHub named secret was bound in this snapshot. Absence in app template is not a proof no value exists inside an opaque image; such image-only values are UNKNOWN and cannot establish proper deployment. No listSecrets or private-key content read was needed for this blocked phase.

Editing GitHub callback URLs on an existing registration does not require secret rotation. Use root `.env` credentials only after matching that registration through an approved safe validation; no E2E fallback or new App. This task does not automatically stage all available credentials because the trusted full-preflight/transport and runtime gates remain unmet. Historical Windows/Cloud Shell secret staging approvals are not authorization to ignore current readiness or initialize transfer state here.

## 6. Data Protection — rollout gate, not an origin-setting error

[Program](../../UniNet.API/Program.cs#L24) configures `UniNet.GitHubIntegration` and optional filesystem/certificate repository. [Later Assessor registration](../../UniNet.API/Program.cs#L138) can change the shared options if its KeyRingPath is supplied. [Token purpose](../../UniNet.API/Services/GitHubTokenProtector.cs#L10) remains `UniNet.GitHubOAuth.Token.v1`. None changed or probed with live protected data.

Observed template has no persistent volume/mount. Current-ring secure backup and unresolved historical key compatibility remain as documented in prior handoff; backup existence alone is not restart-safe deployment proof. The dedicated **Cloud Shell storage is not the Backend key repository**. No mount/key transfer/repository/discriminator change is permitted by this task's safety constraints.

Even adding only CORS or return-target env changes the app revision template. A replacement can discard ephemeral container files. Without an approved preservation/compatibility/restore/rollback plan, no CORS-only exception was invented. No image rebuild is needed for the public URI/map changes; no new image was built/deployed. The current tag's source/rollback identity still requires verification before a future rollout; source code's validator is not evidence of deployed key compatibility.

**DP=BLOCKED; OAuth=BLOCKED; App=BLOCKED; Sync remains DISABLED.** `GitHubApp__Enabled=true` and validation cannot be set while credentials/PEM/certificate/return-map/persistence prerequisites are incomplete. Enabling validation prematurely can fail startup. Master workers control unrelated jobs and must remain false, as requested.

## 7. Azure access and revision before/after

- The latest safe read helper obtained an app snapshot (revision latest/ready 0000003; existing OFF flags; correct callbacks), but failed the complete ARM verification sequence with **TLS_OR_TRANSPORT_FAILURE**. Therefore full fresh revision Healthy/replica/stability verification is **NOT_VERIFIED**, not inferred from health 200.
- Shared Portal initially was `UE_SessionExpired`; reopening reached home but tenant discovery still returned connection resets and did not establish the approved subscription. No Portal write or Cloud Shell init performed.
- Revision before: **0000003 observed in this run's partial app read**, prior Healthy evidence retained as historical.
- Revision after: **no revision write by this task**. No newly deployed revision exists from this work; fresh terminal state NOT_VERIFIED because complete ARM reads failed.
- Azure configuration writes/secret writes/restarts/scales/traffic changes: **0**.
- FE/Vercel writes: **0**. Backend application source edits: **0**.

## 8. Concrete next sequence

1. Resolve Backend DP restart safety with the separately reviewed architecture, current-key preservation/compatibility and rollback, without editing name/purpose or resetting keys. This is a technical blocker, not a request to rotate secrets.
2. Establish trusted full Azure reads/fresh preflight. Prepare secret references from root only and verify App registration/key/secret/grant dependencies without enabling workers. No need to ask for credentials already present locally; investigate provider ownership through an explicitly safe check when ready.
3. Have the Vercel deployment owner make the existing requested `/github/callback` path reachable and confirm its GitHub-capable build/request target. **Not authorized for agent changes in this task**. This requires a separate FE action; Backend cannot make Vercel return 200 by adding env.
4. After gates, apply the exact map/CORS merge in one guarded environment-only rollout, preserving callbacks and current image. Do not activate App as part of the first public-origin binding step unless all its validated crypto prerequisites have independently passed. Stop on unhealthy revision and inspect/explicit rollback; no retry loop.
5. Read back new revision/health/CORS/maps/callbacks and compare core refs/flags. Only then perform separately scoped real-user OAuth Start → callback → Vercel → Complete; App authorization separately verifies credentials/grants. No automatic user consent or webhook deliveries.
6. Keep Sync/manual/scoped/master flags false until their own dependency/test authorization. No contribution/scoring/finalization.

### Final state categories

| Item | Decision |
|---|---|
| Vercel HTTPS origin/target syntax and local source map contract | READY_FOR_CONFIGURATION |
| Azure OAuth/App callback URI syntax | READY; observed correct values preserved |
| CORS from Vercel | BLOCKED — Allow-Origin absent |
| Vercel callback direct route | BLOCKED — 404 |
| Effective deployed FE returnTarget | NOT_TESTED; source fallback App=e2e needs compatibility map if unchanged |
| Data Protection restart/token compatibility | BLOCKED |
| GitHub credential bindings | BLOCKED / not present in observed Azure template |
| OAuth/App E2E | NOT_TESTED and BLOCKED |
| Runtime rollout | NOT_PERFORMED, no restart-safe preflight proof |

The former localhost-only production return decision is superseded by the confirmed Vercel origin; this task did not copy any localhost/Render/ngrok/Swagger value into a Production map. Because no update was applied, it does not claim the missing map was deployed or all old values removed. All approved independent inspection/preparation is complete; enabling the integration cannot be certified under the remaining explicit safety conditions.
