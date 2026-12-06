# UniNet — Azure GitHub OAuth/App URL audit

Date: 2026-11-28 Asia/Saigon. **READ-ONLY. No provider/Azure configuration changed.**

## 1. Copy/paste values for GitHub Developer Settings

The callbacks below are verified against source, deployed OpenAPI and Azure callback bindings. Their **URL contracts are correct**, while authorization/webhook execution remains blocked by the dependencies in section 6. No OAuth consent, callback invocation, token exchange or webhook delivery was run.

| GitHub Settings Field | Exact URL | Source Verified | Required | Notes / classification |
|---|---|---|---|---|
| OAuth App Homepage URL | `https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/` | YES: root route and live HTTP 302 | Required registration metadata | **VERIFIED_READY**, as a temporary technical Backend homepage; redirects to Swagger, not the UniNet FE. Replace with a real public product homepage when available, not with callback |
| OAuth App Authorization Callback URL | `https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/oauth/callback` | YES: controller, deployed OpenAPI, Azure env | Required for this web OAuth flow | **VERIFIED_REQUIRES_CONFIG**: exact provider callback to enter; Azure already uses it, GitHub registration not freshly inspected; full flow BLOCKED |
| OAuth Web Return URL | `http://localhost:8081/github/callback` | YES: FE route and Backend loopback validation | Required named Backend return-target entry for local FE testing; **not a GitHub settings field** | **VERIFIED_REQUIRES_CONFIG** for temporary local FE only; Azure has no return-target map; CORS/credentials/DP missing |
| Production FE Web Return URL | `NOT_CONFIGURED` | NO deployed FE supplied/found | Needed for a deployed FE flow | **BLOCKED**; do not invent an HTTPS FE domain |
| GitHub App Homepage URL | `https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/` | YES: root route and live HTTP 302 | Required registration metadata | **VERIFIED_READY**, temporary API/Swagger homepage, not a frontend return target |
| GitHub App Callback URL | `https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/github/app/authorization/callback` | YES: controller, deployed OpenAPI, Azure env | GitHub field optional generally; **required by UniNet user-token flow** | **VERIFIED_REQUIRES_CONFIG**: App authorization callback; App flag OFF, full flow BLOCKED |
| GitHub App Setup URL | **Leave empty** | YES: no dedicated setup/installation callback route found | Optional for this non-Marketplace setup | **NOT_IMPLEMENTED**: do not put either authorization callback here |
| GitHub App Webhook URL | `https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/webhooks/github/app` | YES: POST controller and deployed OpenAPI | Required when enabling App webhooks | **VERIFIED_REQUIRES_CONFIG**: route exists; receiving currently BLOCKED with App OFF/missing secret bindings |
| Legacy repository webhook URL | `https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api/webhooks/github` | YES: separate POST controller and deployed OpenAPI | Only if separately using legacy repository hooks | **VERIFIED_REQUIRES_CONFIG**, not the GitHub App webhook URL; distinct secret/source |

`FRONTEND_PRODUCTION_RETURN_URL = NOT_CONFIGURED`

Homepage is informational registration metadata, not used by the OAuth redirect generator. The verified Azure root is a practical temporary value since FE is local; it currently exposes API documentation. This report does not claim a deployed product homepage or recommend using Swagger as an OAuth completion handler.

GitHub defines homepage/callback fields for OAuth registration: [Creating an OAuth app](https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/creating-an-oauth-app). For GitHub Apps, the setup URL is separate from user authorization and optional outside Marketplace requirements: [About setup URL](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/about-the-setup-url).

## 2. Backend endpoint map — methods matter

Base: `https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io`.

| Function | Method and exact route | Authorization / behavior |
|---|---|---|
| Begin account OAuth | `POST /api/github/oauth/start` | UniNet login required; body `{ "returnTarget": "expoWeb" }` only when that Backend map key exists |
| GitHub returns account code/state | `GET /api/github/oauth/callback` | Anonymous provider callback; state must match a live persisted flow |
| FE completes account linking | `POST /api/github/oauth/complete` | UniNet login required; body `{ "flowId": "<actual flow ID>" }`; **never put this URL in GitHub settings** |
| List verified account connections | `GET /api/github/connections` | UniNet login required |
| Begin App user authorization | `POST /api/projects/{projectId}/git/app/authorization/start` | Student role plus project manager/creator authorization; own active OAuthConnectionId required |
| GitHub returns App user code/state | `GET /api/github/app/authorization/callback` | Anonymous route, App feature/config/state guards; saves encrypted App user credential |
| App completion endpoint | **None** | No App completion POST; callback itself completes this flow |
| List project-visible credentials/installations | `GET /api/projects/{projectId}/git/app/credentials`, `/installations?credentialId=...` | Authorized Student/project manager, feature checks |
| List installation repositories | `GET /api/projects/{projectId}/git/app/installations/{installationId}/repositories?credentialId=...` | Provider user/grant checks, not installation_id trust |
| Link selected repository | `POST /api/projects/{projectId}/git/app/repositories/link` | Explicit confirmation with credentialId, installationId, repositoryId; callback does not auto-link |
| Receive App webhook | `POST /api/webhooks/github/app` | Anonymous HTTP route but feature/secret/signature verification enforced |

`{projectId}`, IDs and `flowId` are actual runtime identifiers, not registration URL placeholders to paste into GitHub. Do not open the POST start route as a browser GET or handcraft a state/code query. Such requests do not test consent readiness.

Sources: [OAuth controller](../../UniNet.API/Controllers/GitHubOAuthController.cs#L8), [App controller](../../UniNet.API/Controllers/GitHubAppAuthorizationController.cs#L16), [App webhook controller](../../UniNet.API/Controllers/GitHubAppWebhookController.cs#L12), [legacy webhook controller](../../UniNet.API/Controllers/GitHubWebhookController.cs#L9).

## 3. OAuth flow, state and return validation

[OAuth StartAsync](../../UniNet.Application/Services/GitHubOAuthService.cs#L25) validates current account/config/allowlisted named target, creates random 32-byte URL-safe state, stores its SHA-256 hash and flow expiry in the database, and returns flowId/authorizationUrl/expiresAt. It explicitly sends configured `redirect_uri`, client_id, scope and state to GitHub. [Authorization URI](../../UniNet.Application/Services/GitHubOAuthService.cs#L318).

[ProcessCallbackAsync](../../UniNet.Application/Services/GitHubOAuthService.cs#L52) checks state length/hash lookup, expiry and one-use status with optimistic concurrency. It exchanges the provider code, verifies provider identity, encrypts pending credentials and returns the allowlisted FE destination with `githubFlowId` and `githubStatus=ready` on success. Completion is still required. [CompleteAsync](../../UniNet.Application/Services/GitHubOAuthService.cs#L138) verifies the initiating UniNet account owns the flow, its status/expiry and provider account before persisting the connection transactionally.

OAuth state itself is random and **DB hash-backed**, not a Data Protection cookie or encrypted state string in this implementation. A restart does not inherently invalidate that DB record if DB/expiry/config remain valid. But callback/complete require protected pending/user tokens, so losing DP keys can prevent completing a still-valid flow. Restart compatibility was not tested and must not be inferred from the state hash.

[OAuth return validator](../../UniNet.Application/Services/GitHubOAuthService.cs#L348) permits HTTPS, loopback HTTP, or explicitly allowlisted mobile schemes; rejects userinfo/fragments/unsafe schemes. The start request supplies a **map key**, not arbitrary return URL. No origin wildcard or open redirect is introduced. OAuth requests require configured credentials, nonempty scopes/return maps and an existing `GitHub:KeyRingPath`; official GitHub hosts are enforced for provider endpoints. [Configuration guards](../../UniNet.Application/Services/GitHubOAuthService.cs#L296).

The configured OAuth callback is also sent during code exchange: [provider client](../../UniNet.API/Services/GitHubProviderClient.cs#L22). GitHub's saved callback and this exact URI must be compatible. Editing the callback of the **same OAuth/App registration does not require generating a new Client ID or rotating its Client Secret**. Existing correct credentials must later be bound securely on Azure. If a different GitHub registration is intentionally chosen, its credentials/App ID/key must match as one set; do not mix E2E and Production apps.

## 4. GitHub App authorization vs installation/setup

[App authorization service](../../UniNet.Application/Services/GitHubAppAuthorizationService.cs#L20) is a stateful **user authorization** flow. It validates manager permission and the caller's OAuth connection, stores a random-state hash/expiry and redirects to `https://github.com/login/oauth/authorize` with **App Client ID**, configured callback and state. It does not generate a stateless installation setup callback.

[App callback](../../UniNet.Application/Services/GitHubAppAuthorizationService.cs#L45) consumes that flow, checks provider user matches the chosen OAuth connection, rechecks manager authorization, stores DP-protected App user tokens and redirects with `githubAppFlowId` / `githubAppStatus=completed` or `failed`. [Return target validation](../../UniNet.Application/Services/GitHubAppAuthorizationService.cs#L113) permits HTTPS/loopback HTTP at request time; [startup readiness](../../UniNet.API/Services/GitHubDeploymentReadiness.cs#L16) requires HTTPS App return targets when validation/enabling is requested. This policy mismatch means the current local HTTP return is **not a ready production App configuration**; do not bypass it.

No Backend route accepting installation_id/setup_action as a completed installation was found. Do not populate Setup URL with `/api/github/app/authorization/callback`: that endpoint needs an existing UniNet-created state/code flow. Also do not enable **Request user authorization (OAuth) during installation** assuming unsolicited installation redirects can satisfy the service's persisted flow. Keep the reviewed UniNet-started authorization flow; changing that checkbox/installation UX needs separate implementation verification. With Setup blank, Redirect on update has no functional setup destination here.

FE uses provider-returned validated installation configurationUrl, otherwise `https://github.com/settings/installations`; it does not guess an App slug/install URL. [FE access helper](../../../UniNet_FE/src/utils/github-repository-access.ts#L7). App installation itself is done on GitHub by the authorized owner; discovery/management uses a user token. [Grant verifier](../../UniNet.Application/Services/GitHubAppUserGrantVerifier.cs#L10) verifies user numeric identity, unsuspended installation membership, repository readability and administrator capability for management. Installation ID is not a shared env variable or proof of authorization. Production App ID/installation IDs/grants are **UNKNOWN** from this audit; no database or provider credential was read to fetch them.

App JWT creation uses a securely configured private PEM and App Client ID; a numeric App ID is separate and used in verification/fencing. Installation tokens are explicitly scoped to one repository ID: [installation token provider](../../UniNet.Application/Services/GitHubAppInstallationTokenProvider.cs#L42). No token was issued here. [PEM loader](../../UniNet.API/Services/GitHubPrivateKeyConfiguration.cs#L9) supports explicit PEM or a configured file; a Windows local path is not an Azure Linux secret mount. No PEM/PFX/key content was opened in this audit.

### App permissions and events — source-required, not actual provider state

Repository permissions for the existing read pipeline:

| GitHub repository permission | Minimum | Reason |
|---|---|---|
| Contents | Read-only | Branches, commit facts and releases |
| Pull requests | Read-only | PRs, commits/files, reviews and review comments |
| Issues | Read-only | Issues, issue comments and issue events |
| Metadata | Read-only (GitHub baseline) | Repository/installation metadata |

Evidence: [provider category routes](../../UniNet.API/Services/GitHubProviderClient.cs#L96), [App user grant validation](../../UniNet.Application/Services/GitHubAppUserGrantVerifier.cs#L21). No write permission is needed by those reads; being repository administrator as a user is separate from granting the App Administration write. No additional organization/account write permission is justified by this audit.

For webhook-driven supported activity updates, subscribe to **Push**, **Pull request**, **Pull request review**, **Pull request review comment**, **Issues**, **Issue comment**, and **Release**. Lifecycle receiver handles **installation** and **installation_repositories** (GitHub's installation lifecycle deliveries may be automatic rather than selectable checkboxes; verify their availability in the current UI). These are required for the full corresponding webhook behavior, not prerequisites to perform an unrelated read-only/manual polling path. No deliveries were tested or manufactured.

[App webhook routing](../../UniNet.Application/Services/GitHubAppWebhookService.cs#L20) validates feature availability, configured secret and exact HMAC-SHA256 signature before payload processing, then stages deliveries. [Signature validator](../../UniNet.Application/Services/GitHubWebhookService.cs#L146) uses `X-Hub-Signature-256`, raw bytes and fixed-time comparison. App and legacy repository secrets must be distinct. Consumer re-verifies App ID, installation/grants/repository; HTTP Accepted does not imply evidence sync completed. Workers OFF prevents normal consumption. Actual saved provider permissions/subscriptions/webhook secret match remain **UNKNOWN** in this task; the earlier deployment report's provider-webhook mismatch is historical, not freshly revalidated.

## 5. Frontend return — local FE is not the Backend origin

`FRONTEND_PRODUCTION_RETURN_URL = NOT_CONFIGURED`

Current known FE environment is local Expo Web at `http://localhost:8081`. Its implemented route is `http://localhost:8081/github/callback`: [Expo Router route](../../../UniNet_FE/src/app/github/callback.tsx#L1). Root `http://localhost:8081` alone is **not** the implemented completion screen.

[beginGitHubOAuth](../../../UniNet_FE/src/utils/github-oauth.ts#L21) selects EXPO_PUBLIC_GITHUB_OAUTH_RETURN_TARGET, otherwise `expoWeb` on web / `expoNative` on native. It saves flow/account/project metadata in sessionStorage on web and navigates in the same tab. [Callback screen](../../../UniNet_FE/src/components/projects/github/GitHubCallbackScreen.tsx#L12) requires same authenticated UniNet account + matching pending flow + `githubStatus=ready`, then calls OAuth complete. Navigating directly to the FE callback without that flow is expected to fail.

Temporary local configuration **proposal only**:

```text
GitHub__ReturnTargets__expoWeb=http://localhost:8081/github/callback
EXPO_PUBLIC_GITHUB_OAUTH_RETURN_TARGET=expoWeb
EXPO_PUBLIC_API_URL=https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/api
Cors__Origins__0=http://localhost:8081
```

No values were applied. Loopback HTTP is source-supported for OAuth, but the browser returning from GitHub must run on the same machine hosting Expo; localhost on another device points to that device. Keep sessionStorage/account state intact and run FE on port 8081. DP, credentials and CORS still block the current Azure round trip.

For App, [FE service](../../../UniNet_FE/src/services/project-github.service.ts#L16) defaults to return target `e2e` unless EXPO_PUBLIC_GITHUB_APP_RETURN_TARGET overrides it. Azure has no matching return map; E2E Swagger return configuration is not an Azure Production setting. FE can display an App return notice, but does not call an App completion POST. Request-time loopback support does not override the stricter App startup validation. An approved HTTPS tunnel **to FE 8081**, or future real FE deployment, could supply an App HTTPS return target after validating/reviewing its exact URL. Do not use an old Backend ngrok URL or an arbitrary Azure Backend page instead. No current tunnel was assumed verified.

Native: app scheme `uninet` exists in [app.json](../../../UniNet_FE/app.json#L8); default target `expoNative` requires a configured allowed URI/scheme such as the previously documented `uninet://github/callback`. No Azure native allowlist or device E2E was verified; not a ready web return replacement.

### Existing public config drift

Only public URL/target keys were inspected, never secret values:

| File | Found | Consequence |
|---|---|---|
| BE root `.env` | OAuth/App callbacks still `https://uninet-be.onrender.com/...`; both `ReturnTargets__web=http://localhost:8081` | Wrong callbacks for direct Azure import; FE root return misses `/github/callback`, target key `web` differs from default `expoWeb` |
| Azure app env | Both callbacks already exact Azure URLs; skip-local-env=true | Root Render values do **not** currently override Azure |
| BE `.env.github-app.e2e` | Callback host `outwit-salami-hug.ngrok-free.dev` | Isolated E2E config; do not copy to Production or overwrite as part of this audit |
| FE `.env` | EXPO_PUBLIC_API_URL points to Render `/api` | Fallback/non-development builds can still use Render if no stronger env |
| FE `.env.development` | EXPO_PUBLIC_API_URL points to exact Azure `/api` | Development file is prepared; actual running Expo process override still UNKNOWN |

No selected return-target env override was found in the inspected FE env files; source defaults therefore matter. [API base handling](../../../UniNet_FE/src/constants/config.ts#L1) removes a trailing slash; [GitHub service](../../../UniNet_FE/src/services/project-github.service.ts#L6) adds `/api` only if base lacks it, avoiding `/api/api`. E2E launcher intentionally supplies local Backend separately. Nothing was edited.

## 6. Fresh Azure configuration and DP readiness

Windows read helper partially collected app metadata but could not finish its ARM read sequence due TLS/transport error; it was **not** reported as complete PASS. A successful authenticated Cloud Shell CLI read supplied fresh app metadata, then a separate revision read confirmed:

| Item | Actual observation |
|---|---|
| Target app FQDN | uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io |
| Latest / ready / active revision | uninet-backend-api--0000003; active=true; Healthy; replicas=1 |
| Image | docker.io/trangtanduoc/uninet-api:1.0; source/digest parity not attested |
| App provisioning | Succeeded |
| Environment | ASPNETCORE_ENVIRONMENT=Production; UNINET_SKIP_LOCAL_ENV_FILE=true |
| GitHub__CallbackUrl | Correct Azure OAuth callback in section 1 |
| GitHubApp__CallbackUrl | Correct Azure App callback in section 1 |
| GitHub__Scopes__0 | PRESENT literal; value not emitted in this audit |
| GitHub__ReturnTargets__* | MISSING from app env |
| GitHubApp__ReturnTargets__* | MISSING from app env |
| GitHubApp__Enabled / ValidateDeployment | false / false |
| GitHubSync__Enabled / BackgroundWorkers__Enabled | false / false |
| GitHubSync ManualEnqueue/ScopedManual names | PRESENT; previous OFF evidence retained, values not newly emitted by the filtered CLI |
| GitHub OAuth Client ID/Secret binding | MISSING from app env; effective image-only credential UNKNOWN |
| App AppId/ClientId/ClientSecret/PEM/path/WebhookSecret binding | MISSING from app env; effective image-only credential UNKNOWN |
| GitHubWebhook__Secret binding | MISSING from app env |
| GitHub key-ring/certificate config binding | MISSING from app env |
| Volumes / container mounts | None (null in ARM response) |
| Named Azure secrets | Six names: DB/JWT/registry and three Cloudinary; no named GitHub credential secret in collection |
| Health | HTTP 200; constant liveness, not GitHub readiness |
| Localhost:8081 CORS | Login/SignalR OPTIONS 204 without Allow-Origin; no currently usable browser CORS proof |

Secret classification: **MISSING deployed binding / UNKNOWN effective hidden-image value**. No listSecrets call, decrypted secret access, PEM/PFX content, connection string, JWT or token was requested. Metadata secret names are not secret values. No GitHub provider configuration read was made using credentials in this audit.

DP: [Program initial registration](../../UniNet.API/Program.cs#L24) selects `UniNet.GitHubIntegration`, optional filesystem/certificate protection. [Later Assessor registration](../../UniNet.API/Program.cs#L138) can change shared application name/repository if its path is configured. [Token purpose](../../UniNet.API/Services/GitHubTokenProtector.cs#L10) is `UniNet.GitHubOAuth.Token.v1`. Do not change any of these to make an enablement check pass.

No persistent Backend volume exists in this fresh template. Prior ephemeral ring backup/legacy Assessor compatibility remain separate unresolved work. The new **Cloud Shell** persistent share does not mount into or protect the **Backend** key ring. Key persistence across Backend replacement/restart and multi-instance sharing are **NOT VERIFIED**. No restart or unprotect probe was performed. A single current replica does not eliminate future restart/key-loss risk.

App source gates return GITHUB_APP_DISABLED when OFF; account OAuth has no universal GitHub Enabled flag and is guarded by its own credentials/keyring/targets. [Availability](../../UniNet.Application/Services/GitHubAppAvailability.cs#L7). Master/Sync OFF disables intended background consumption; configuring a URL cannot enable its worker or prove sync/evidence/contribution readiness.

## 7. Manual entry instructions — no changes performed by agent

### OAuth App

GitHub → Settings → Developer settings → OAuth Apps → **the existing UniNet OAuth App**:

1. Homepage URL: paste the Azure root from section 1 as temporary API homepage, or retain a separately verified real product homepage. Do not paste the FE return/callback here.
2. Authorization callback URL: paste exactly the OAuth callback from section 1 (HTTPS, no appended `/complete`, no query/state).
3. Keep this registration's Client ID/Client Secret. No rotation or new App creation needed for a URL change; Azure still needs correct bindings through the separately approved deployment process.
4. Do not enable unrelated device-flow/options as part of changing callback URLs. Production OAuth consent testing must wait for readiness approval.

### GitHub App

GitHub → Settings → Developer settings → GitHub Apps → **the matching UniNet GitHub App**:

1. Homepage URL: Azure root from section 1, acknowledging it is Swagger/API metadata currently.
2. Callback URL: exact **App** authorization callback from section 1, not OAuth-account callback.
3. Setup URL: **blank**. There is no verified setup handler. Do not construct `/setup`, `/installation/callback`, `/api/github/app/callback` or replace it with an authorization endpoint. GitHub documents setup as optional and different from callback. [Setup semantics](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/about-the-setup-url).
4. Webhook URL: exact `/api/webhooks/github/app` URL. Do not use legacy `/api/webhooks/github` for App deliveries.
5. **Webhook Active: do not activate now based on this audit.** Target App receiver is OFF/missing config; activation can generate deliveries and failed retries. Desired eventual state is Active only after the receiver's credentials/signature/dependencies and intended event scope are separately approved. If already active, review with operator before changing; agent did not inspect or toggle it.
6. SSL verification: keep enabled. Webhook secret must match the securely deployed App secret and differ from legacy secret; never paste it into chat/docs. Current values/match UNKNOWN.
7. Permissions & events: read-only Contents, Issues, Pull requests, Metadata; activity events listed in section 4 when webhook activation is approved. Provider may request installation owner acceptance for permission changes; no acceptance was simulated.
8. Do not treat automatic OAuth-on-install redirects as a supported substitute for UniNet's stateful Start. Leave that workflow unchanged/off unless separately verified. Do not select a setup redirect merely to force activation.

GitHub's [App registration guide](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/registering-a-github-app) describes optional callback/setup fields, Active/webhook URL and permission/event selection. The UniNet source imposes additional requirements for its chosen web flow. Exact current GitHub saved settings remain UNKNOWN until the owner reviews them.

## 8. Safe verification checklist after the operator saves URLs

- [ ] Compare GitHub saved callback text with section 1 and Azure existing callback bindings; no localhost/Render/ngrok in the Production provider callback.
- [ ] Confirm correct OAuth registration vs GitHub App registration; IDs/secrets/key belong to that same registration without rotating credentials just for URL edits.
- [ ] Setup stays blank; do not use installation_id alone as proof of a grant.
- [ ] Do not activate webhooks/test delivery yet while App is OFF; no misleading success from route existence.
- [ ] Resolve Backend DP persistence/compatibility and secure credential bindings, return-target map and exact Expo CORS policy through separate approved deployment.
- [ ] Resolve App return-target HTTPS policy before promising automatic FE return. For account OAuth local loopback, map expoWeb to the actual `/github/callback` route.
- [ ] Only after separate scoped test approval: authenticated Start → real user consent → correct Backend callback → matching FE pending flow → OAuth Complete; verify connection/ownership, not an arbitrary callback GET.
- [ ] App flow separately: own connection + manager Start → App callback → credential/grant discovery; no App Complete POST. Installation/link confirmation remains explicit.
- [ ] Only after webhook activation/test-event approval: verify signature-valid persisted delivery and separately consumer result; do not infer Completed sync from HTTP 202.
- [ ] Preserve workers OFF until explicitly approved; no database migration/reset, scoring/publication or production-key transfer is part of this URL work.

## 9. Audit operations and final verdict

Executed: source/handoff/public URL-key reads; sanitized Azure app/revision CLI reads; public GET `/health`=200, `/`=302→Swagger, `/swagger/v1/swagger.json`=200. Deployed OpenAPI advertises both callbacks, starts, OAuth complete and the two distinct webhook POSTs. No callback/start/complete/receiver route was invoked. Swagger presence is route-registration evidence, not a claim the full deployed binary matches every current source policy.

No source/env edits (BE or FE), Azure/GitHub settings update, credential/key content read, database access, OAuth consent, provider auth, webhook test, token issue, restart, worker enablement, migration or resource change. This report is the only requested deliverable written in the repository.

**URL contracts: VERIFIED. GitHub saved registration values: UNKNOWN. Production OAuth/App E2E readiness: BLOCKED.** Exact Azure callback/webhook URLs can be prepared in Developer Settings, but the independent credential/return-target/DP/CORS/activation gates must be resolved before claiming usable integration.
