# UniNet — Synthetic rehearsal resume: authentication gate blocked

Resumed on user confirmation of local Docker Hub login. **Stopped at the first registry authentication gate as requested.** No build/push, resource provisioning, job execution, production backup access or Azure configuration write occurred in this resume.

## Verification

- Fresh production preflight: correct approved subscription/resource group/app, Succeeded, latest=healthy 0000003, Single mode, 3 secrets/16 env/0 volumes; worker-off guard PASS.
- Existing Windows docker-credential-desktop store returned expected publisher **trangtanduoc** and a nonempty credential. Secret was held in RAM, not printed or modified.
- Publisher's read-only Docker Hub token request for repository **trangtanduoc/uninet-dp-rehearsal**, pull/push scope, returned **HTTP 401**.
- The publisher stopped before SDK build/push. No alternative credential/store/registry was selected and Production registry secret was not read or used as a fallback.
- A username match/nonempty stored credential is not successful authentication. Could not verify push permission or a new image digest.

## Requested status

| Item | Result |
|---|---|
| Docker Hub authentication | **FAIL — 401 in agent's current Windows credential context** |
| Synthetic image digest | **NOT VERIFIED** |
| Storage provisioning | **NOT RUN in this resume; no resources created by this task** |
| Execution A / B | **NOT RUN / NOT RUN** |
| Persistence | **NOT VERIFIED** |
| Production unchanged | **YES**, checked against this resume baseline |

Final production check: same latest/healthy revision uninet-backend-api--0000003 and Single mode, 0 volumes, health 200, workers OFF. Neon/JWT references and registry reference metadata matched baseline. No CORS/traffic/revision changes, migrations, database queries/writes, key transfer or DPAPI backup read.

Storage downstream discovery was not continued after auth failed. Microsoft.Storage registration was completed in the previous attempt; this report does not claim account/share presence from an unperformed fresh storage discovery.

## Next action

Verify login in the **same Windows user/environment used by VS Code/agent**, whose Docker credential store is desktop. A login performed under another Windows user, WSL distribution or a different Docker config may not update the credential that this publisher reads; this is a possibility, not a proven cause of the 401.

Use the trusted local terminal Docker login flow with the expected publisher and a credential permitted to push the synthetic repository. Do not send password/PAT in chat, change/revoke the Azure Backend registry credential or paste tokens into command arguments/logs. The script will verify authenticated push scope before any future build/publish.

Original synthetic resource approval remains applicable after authentication/preflight succeed. Production key transfer/deployment remains outside approval. No commit/push or unrelated worktree cleanup.
