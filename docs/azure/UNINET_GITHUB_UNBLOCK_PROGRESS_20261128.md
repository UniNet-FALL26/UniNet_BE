# GitHub integration unblock — actual progress and remaining decision

Date 2026-11-28. **No Azure configuration or provider mutation performed.** This continuation resolves previously unverified Azure/provider facts and changes the proposed App return URL per explicit user instruction.

## 1. Problems resolved in this run

### Trusted Azure reads restored through existing Cloud Shell

Windows helper again failed full verification with TLS_OR_TRANSPORT_FAILURE. Agent opened the correct existing tenant's Portal and Cloud Shell, without creating resources or resetting storage, and executed filtered CLI/ARM **GETs only**. Live result:

```text
AZURE_READ_PREFLIGHT_PASS
subscription=395259d2-88e2-44e1-8d0e-4d0c4973fde7
revision=uninet-backend-api--0000003
latest=uninet-backend-api--0000003
health=Healthy
active=true
competingDeployments=false
metadataStable=true
volumes=null
mounts=null
workloadProfiles=null
azureWrites=0
```

Read app twice and compared full template/configuration in memory; enumerated deployment metadata (no nextLink/nonterminal operation), revision and environment metadata. Preserved callbacks already point at Azure. OFF flags newly verified: BackgroundWorkers, GitHubSync, ManualEnqueue, ScopedManual, GitHubApp Enabled, GitHubApp ValidateDeployment. No Cors/return-target/GitHub credential bindings in the returned env. Six secret names remain core DB/JWT/registry and three Cloudinary names; no secret values/listSecrets requested. [Reusable read-only command source](../../scripts/azure/cloud-shell-github-read-preflight.py).

This is actual recovered **read** transport, not a claim Windows writes now work or that a new secret-transfer transport is approved. No mutation payload was sent through Cloud Shell.

### Root GitHub App credentials matched current provider registration

Ran [GET-only root registration verifier](../../scripts/azure/check-root-github-registration.py). It reads root `.env` only and the referenced App PEM in RAM; it does not access production DP keys/backups or E2E files. JWT is signed locally and used only for official GitHub GET `/app` and `/app/hook/config`. No OAuth exchange/installation token/event is created.

| Check | Actual result |
|---|---|
| Root OAuth ClientId/ClientSecret | PRESENT; not authenticated by App JWT |
| Root App AppId/ClientId/ClientSecret/WebhookSecret | PRESENT |
| Root App key | PEM file source PRESENT; RSA signing successful |
| GET /app | HTTP 200 |
| Returned App ID / Client ID vs root | MATCH / MATCH |
| App homepage vs Vercel root | MATCH |
| GET /app/hook/config | HTTP 200 |
| Actual App webhook URL vs approved Azure receiver | MATCH — previous reported mismatch resolved |
| SSL verification | Enabled |
| Root App ClientSecret / OAuth ClientSecret validity | NOT_TESTED; GET App JWT cannot validate these code-exchange credentials |
| Provider webhook secret match | UNKNOWN; no value read/compared |

Observed App permissions are contents/read, issues/read, metadata/read, pull_requests/read. Observed selectable event list: issues, pull_request, pull_request_review, push. Full source activity receiver also handles issue_comment, pull_request_review_comment and release; those were **not present** in this returned event list. This is partial webhook coverage, not proof a polling read pipeline is unusable. No provider settings edited to add events. Installation lifecycle events are separate from selectable activity subscription coverage.

Fresh App identity/homepage/webhook facts are now verified instead of repeating the historical mismatch. User-updated callback settings themselves are accepted as owner evidence; GET /app did not establish every saved OAuth App callback/client-secret value. Azure callback bindings are independently verified.

## 2. Requested App root return — updated proposal

User explicitly said `GitHubApp__ReturnTargets` should omit `/github/callback`. Updated [public diff](UNINET_VERCEL_GITHUB_BACKEND_PUBLIC_DIFF_20261128.json):

```text
GitHub__ReturnTargets__expoWeb=https://uninet-pearl.vercel.app/github/callback
GitHubApp__ReturnTargets__web=https://uninet-pearl.vercel.app
GitHubApp__ReturnTargets__e2e=https://uninet-pearl.vercel.app
Cors__Origins__0=https://uninet-pearl.vercel.app
```

`e2e` is only an explicit compatibility dictionary key because local FE source defaults to it for App authorization; it does **not** select E2E credentials/configuration or a Swagger destination. Preserve `web` too. The real deployed App initiation request has not been observed because the inspected public build has no GitHub-flow markers; any other explicit target must be reviewed, not wildcarded.

This App root URI passes source HTTPS return validation. App callback already saves its credential before the return, so no App Complete POST is required. It appends `githubAppFlowId/githubAppStatus` to the root URI. The current Vercel root is reachable; handling those parameters / showing appropriate UI is **NOT_TESTED**. Do not claim automatic repository linking or a success screen simply from root 200.

Account OAuth remains distinct: callback redirects with `githubFlowId/githubStatus=ready`, then FE must invoke OAuth Complete. Removing its callback path would hide the missing completion handler, not solve it. This instruction only changes App targets; OAuth remains on the implemented local-source route.

CORS merge: current template has no indexed origins, so propose index 0. Fresh apply must preserve any origins added since this read and append at a free index if necessary. Do not replace the whole origins array or source defaults. Both GitHub provider callbacks remain the exact Azure routes; the App webhook is a provider/controller URL, not a new invented Backend env variable.

**Azure settings actually applied: NONE.** Public diff update is a local preparation artifact only.

## 3. Vercel 404 — narrowed with evidence, no FE changes

Fresh public GETs:

| Path | Result |
|---|---|
| / | 200; Expo asset index-6f2b9a26cf461475407ffc35dc1b4433.js |
| /login | 404, x-vercel-error=NOT_FOUND |
| /login.html | **200** |
| /github/callback | 404, x-vercel-error=NOT_FOUND |
| /github/callback.html | **404**, x-vercel-error=NOT_FOUND |

Local FE [app.json](../../../UniNet_FE/app.json#L22) uses Expo Router `web.output=static`; local `src/app/github/callback.tsx` exists. Prior same public root asset (3.3M characters) lacked expoWeb, expoNative, githubFlowId, githubAppFlowId and GitHub start/callback route literals, while Azure API hostname was present. This asset filename is unchanged in this read. No source-version/commit metadata from Vercel has been provided, so a specific deployed commit cannot be proven.

**Confirmed:** extensionless login route is not resolved, although login.html exists. **Confirmed:** neither public callback path nor callback.html is available. **Inference, not a confirmed deployment root cause:** exported output may omit callback or use an older/different source/build/output configuration. A pure extensionless rewrite explanation does not account for the absent callback.html by itself. Do not report only a rewrite fix as sufficient.

Minimal separate owner repair proposal (not executed):

1. Inspect the existing Vercel build's Git commit, root directory, build command and output directory. Compare with local GitHub-capable source. Confirm its exported `dist/github/callback.html` actually exists; build the correct source/output if missing.
2. For this static multi-page export, enable the corresponding extensionless HTML serving behavior (e.g. reviewed Vercel cleanUrls setting) **after** confirming artifacts. Avoid blindly rewriting every URL to index.html when the deployed JS does not include the GitHub feature.
3. Verify `/github/callback` serves the intended handler and preserves query parameters; `/login` should resolve correctly. Owner can request this as a separate FE/deployment task. Current task forbids agent FE/Vercel changes, so none were made.

Reference contracts: [Expo static export](https://docs.expo.dev/router/web/static-rendering/) generates HTML per route; [Vercel project configuration](https://vercel.com/docs/project-configuration) controls routing. These references explain the proposed inspection direction; they do not establish the unknown Vercel deployment commit or authorize a Frontend change.

App root return avoids the App-specific missing route as requested but does not fix account OAuth or establish that the GitHub UI exists in this deployment.

## 4. Data Protection — fresh evidence and exact unresolved boundary

Fresh ARM template still has no volume/mount or GitHub keyring/certificate binding. A non-mutating `az containerapp exec` **metadata-only find** on pinned revision 0000003 returned one constant `KEY_FILE` marker for one matching file under `/home/app/.aspnet/DataProtection-Keys`; cluster reported success. No key contents, names/IDs, descriptors, XML, encrypted backup or token plaintext was printed/read. Connection identified existing replica `uninet-backend-api--0000003-66588fffd9-tfmsk`.

An initial compound shell metadata command failed due CLI argument quoting (Unterminated quoted string), before returning key metadata. It was replaced with a direct read-only `find` command without shell quoting; no production-state mutation or key operation was replayed. The successful marker proves current file presence, not effective provider identity, original backup byte equality, decryption compatibility or persistence after replacement.

Existing evidence retained:

- Current ring backup report: one file securely DPAPI-backed up from revision 0000003; restoration verified then. No backup was reopened/transferred this task.
- Historical inventory: no GitHub protected values at its old read point; six Assessor ciphertexts referenced four other key IDs. Those are **historical**, not a fresh DB inventory; no DB query/decryption was run here. Do not infer there are no GitHub ciphertexts now or that Assessor data may be discarded.
- Source shared registration initially names `UniNet.GitHubIntegration`; setting Assessor KeyRingPath later could change global options/name to UniNet. Purpose `UniNet.GitHubOAuth.Token.v1` remains unchanged. No such changes performed.

**Current result:** key exists in current ephemeral replica; restart/revision durability and rollback of protected values still **NOT VERIFIED**. Health 200 and successful GET App authentication cannot fill this gap. `GitHubOAuthService.EnsureOAuthConfigured` requires a valid persistent KeyRingPath, so binding credentials alone is not sufficient.

Microsoft requires protecting access to the key repository and preserving app isolation settings; explicit repositories also need appropriate key-at-rest protection. [DP configuration](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-8.0), [key repositories](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-storage-providers?view=aspnetcore-8.0).

### Concrete DP approval proposal — preserve filesystem first

Preferred existing architecture remains the already registered `uninet-dp-smb` Azure Files repository (DP account/share, **not Cloud Shell share**). Before any real key transfer/mount, approve only an isolated **synthetic storage compatibility rehearsal** on a supported configuration preserving non-root UID/GID/private access, with current app discriminator/purposes. Do not rerun the rejected Job PUT or remove mountOptions merely to pass. Public Microsoft issue [#1906](https://github.com/microsoft/azure-container-apps/issues/1906) still has Needs: triage, no technical support answer in this fresh read; v2/regular-App support is not established by assumption.

Production transfer scope, **only after rehearsal/support/config validation**: securely restore already verified backup without overwriting conflicting key IDs/revocations; verify effective provider/name/current ring inventory and a fresh protected-value inventory; compare original key material and dependencies inside the protected process; synthetic protect-before/unprotect-after-replacement and old-ciphertext compatibility checks with approved no-plaintext output; mount repository with proven access controls. Keep any GitHub path/name compatible with existing effective provider and do not set Assessor path as a workaround. Existing snapshot/backup evidence must remain intact.

No new resource is needed merely to write a plan or inspect current metadata, but an isolated probe resource or provider migration requires separate approval and exact cost/config review before creation. No new one was created here.

### Concrete alternative if filesystem support remains blocked

Prepare a separately reviewed **Azure Blob key repository migration**, not a new empty ring. Candidate resource: private blob container `uninet-dp-keys` and repository blob `keyring.xml` in the existing DP StorageV2 account, scoped app identity/role and explicit key-at-rest protection. This would require Backend package/provider code + immutable image rollout, container/identity/RBAC resource review and cost approval. Preserve validated existing XML elements/key IDs/revocations, application discriminator and purposes; use a collision/no-overwrite guarded importer and synthetic compatibility/rollback rehearsal before production keys. Do not upload concatenated XML or reset keys. Current source is filesystem-only and existing image has no verified Blob setup: **this cannot be enabled by env-only change**.

This alternative is a specific approval path, not authorization to create the container/identity/role or change key storage. If chosen, it is an architectural change; the user's “no new image if only env changes” rule still holds for ordinary return/CORS settings. No Blob change implemented now. DP access design and historical missing keys remain separate compatibility gates; changing provider does not recover unknown historical keys.

Rollback must keep both old/new code able to read the same preserved keys and retain certificates; returning traffic to a revision name alone is not sufficient if its ephemeral filesystem is gone. No safe automated rollback is claimed without restored key access. No current ring reset or new global ApplicationName is proposed.

## 5. Credential binding plan — values not included

Use the root credentials now matched to the App where possible. No need to ask user to paste existing secrets or generate a replacement App/key. Proposed existing-controller candidate names remain:

| Azure env binding | Proposed app secret/source | Gate |
|---|---|---|
| GitHub__ClientId | uninet-github-clientid-20261127r1 / root GitHub__ClientId | Match OAuth registration separately; DP+return map before use |
| GitHub__ClientSecret | uninet-github-clientsecret-20261127r1 / root GitHub__ClientSecret | No read-only client-secret validity proof |
| GitHubApp__ClientId | uninet-githubapp-clientid-20261127r1 / root App ClientId | Root App ID/client match verified |
| GitHubApp__ClientSecret | uninet-githubapp-clientsecret-20261127r1 / root App ClientSecret | Code exchange validity not exercised |
| GitHubApp__WebhookSecret | uninet-githubapp-webhooksecret-20261127r1 / root App secret | Value match with provider UNKNOWN; do not log/read it publicly |
| GitHubApp__AppId | Root numeric AppId as non-secret config | Exact match verified; not copied from E2E |
| GitHubApp__PrivateKeyPem or PrivateKeyPath | Root existing key; reviewed secret/volume transport, no hardcoded Windows path | RSA/App auth verified locally; Azure file/PEM binding NOT configured |
| GitHub keyring/certificate path/password | Reviewed preserved repository and certificate bindings | Separate DP transfer/mount/compatibility approval; no automatic staging |

These secrets are **not staged/bound by this run**. The App startup validator requires OAuth credentials, App credentials/private PEM/webhook, absolute existing ring directory, certificate and HTTPS return map. Enabling `GitHubApp__Enabled/ValidateDeployment` without them can prevent startup. Root PEM availability is not Linux deployed-key readiness. Existing secrets/core refs and old Cloudinary journal are not rewritten.

## 6. Actual changes and readiness

| Area | Applied now | State |
|---|---|---|
| Trusted Azure read access | Existing Cloud Shell successfully used | **PASS** for this read preflight; Windows TLS remains unreliable |
| Root App provider identity/Homepage/Webhook/SSL | Verified GET-only; no settings write | **VERIFIED**, no mismatch remaining for those fields |
| Public diff App return root | Updated local JSON proposal | **PREPARED**, not Azure env |
| Azure return maps/CORS/secret bindings | **NONE** | **BLOCKED by DP restart safety**, not by missing URI syntax |
| Current revision | Before/after no write: 0000003 active Healthy in read | Preserved; no new image/revision |
| GET /health | 200 from direct read helper | Liveness only |
| Vercel CORS | Previous direct OPTIONS absent Allow-Origin; no config write | BLOCKED until guarded rollout |
| Account OAuth | No start/consent/complete/link run | **BLOCKED** (DP/bindings/callback artifact) |
| GitHub App | Enabled=false, ValidateDeployment=false | **BLOCKED**, root return syntax now matches user decision |
| GitHub Sync/manual/scoped/master workers | false | **DISABLED**, unchanged |
| FE/Vercel source/config/deployment | **NONE** | Read-only diagnosis only |
| GitHub provider events/settings | **NONE** | Additional coverage events identified for operator review |
| DP keys/backup/repository/purpose | **NONE** | One current file observed, no key material read/transfer |

No Azure runtime write qualifies as safe under the user-required DP gate, even a public-only CORS/map update. The old blanket “Azure reads blocked” is resolved; the narrower remaining blocker is now evidenced directly. No new generic confirmation is requested for already authorized inspections. Required next operator decisions: approve a specific DP compatibility/persistence route; separately repair/choose the OAuth FE artifact/routing deployment without agent FE edits here; review missing webhook activity subscriptions only when activation is safe. Actual OAuth/App consent and repository linking remain explicit user actions, never automated to manufacture READY.
