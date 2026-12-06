"""Approved environment-storage registration only. Run with Python 3 in Azure Cloud Shell."""
import json
import subprocess
import tempfile
from pathlib import Path

SUB = "395259d2-88e2-44e1-8d0e-4d0c4973fde7"
RG = "rg-uninet-student"
BASE = f"https://management.azure.com/subscriptions/{SUB}/resourceGroups/{RG}"
APP = BASE + "/providers/Microsoft.App/containerApps/uninet-backend-api?api-version=2024-03-01"
ACCOUNT = BASE + "/providers/Microsoft.Storage/storageAccounts/stuninetdp395259d2"
ENV = BASE + "/providers/Microsoft.App/managedEnvironments/uninet-env/storages/uninet-dp-smb?api-version=2024-03-01"
DEPLOYMENT = "uninet-dp-envstorage-20261126-1642"


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def az(args, missing=None, write=False):
    try:
        result = subprocess.run(["az", *args, "--only-show-errors", "-o", "json"],
                                capture_output=True, text=True, timeout=300)
    except (subprocess.TimeoutExpired, OSError):
        raise RuntimeError("WRITE OUTCOME UNKNOWN: reconcile before retry" if write else "Read unavailable; stop") from None
    if result.returncode:
        # Only explicit Azure not-found codes establish absence; no credential/body output.
        if missing and any(f"({code})" in result.stderr or f'"code": "{code}"' in result.stderr
                           or f'"code":"{code}"' in result.stderr for code in missing):
            return None
        raise RuntimeError("WRITE FAILED/UNKNOWN: reconcile before retry" if write else "Azure read/validation failed; response withheld")
    return json.loads(result.stdout) if result.stdout.strip() else None


def get(url, missing=None):
    return az(["rest", "--method", "get", "--url", url], missing=missing)


def production():
    app = get(APP)
    props = app["properties"]
    require(props["latestRevisionName"] == props["latestReadyRevisionName"] == "uninet-backend-api--0000003", "Production revision drift")
    require(props["configuration"]["activeRevisionsMode"] == "Single", "Production mode drift")
    require(not props["template"].get("volumes"), "Production volume drift")
    containers = props["template"]["containers"]
    require(len(containers) == 1, "Unexpected Production topology")
    env = {e["name"]: e for e in containers[0]["env"]}
    for name in ("BackgroundWorkers__Enabled", "GitHubSync__Enabled", "GitHubSync__ManualEnqueueEnabled",
                 "GitHubSync__ScopedManual__Enabled", "GitHubApp__Enabled", "GitHubApp__ValidateDeployment",
                 "AssessorOnboarding__Enabled", "VerificationWorker__Enabled"):
        require(env.get(name, {}).get("value") == "false" and not env[name].get("secretRef"), "Worker-off guard failed")
    adjustment = env.get("GitHubSync__AdjustmentExecutionEnabled")
    require(not adjustment or (adjustment.get("value") == "false" and not adjustment.get("secretRef")), "Adjustment enabled")
    require(env["ConnectionStrings__UniNet"].get("secretRef") == "neon-connection", "Database reference drift")
    require(env["Jwt__Key"].get("secretRef") == "jwt-signing-key", "JWT reference drift")
    registry = props["configuration"].get("registries", [])
    require(len(registry) == 1 and registry[0].get("server") == "docker.io"
            and registry[0].get("passwordSecretRef") == "dockerio-trangtanduoc", "Registry reference drift")
    # Keep comparison in RAM; no environment values or secret references serialized to disk.
    return json.dumps({"template": props["template"], "configuration": props["configuration"]}, sort_keys=True)


def verify_storage(storage):
    require(storage is not None, "Environment storage not found after deployment")
    file = storage["properties"]["azureFile"]
    require(file["accountName"] == "stuninetdp395259d2" and file["shareName"] == "github-keyring"
            and file["accessMode"] == "ReadWrite", "Environment storage mismatch")


def main():
    require(az(["account", "show"])["id"] == SUB, "Wrong subscription; stop")
    baseline = production()
    account = get(ACCOUNT + "?api-version=2023-05-01")
    p = account["properties"]
    require(account["kind"] == "StorageV2" and account["sku"]["name"] == "Standard_LRS"
            and account["location"] == "southeastasia" and p["provisioningState"] == "Succeeded"
            and p["minimumTlsVersion"] == "TLS1_2" and p["supportsHttpsTrafficOnly"] is True
            and p["allowBlobPublicAccess"] is False and p["allowSharedKeyAccess"] is True,
            "Storage Account configuration mismatch")
    share = get(ACCOUNT + "/fileServices/default/shares/github-keyring?api-version=2023-05-01")["properties"]
    require(share["enabledProtocols"] == "SMB" and share["accessTier"] == "Hot" and share["shareQuota"] == 1,
            "Share mismatch")
    deployment_url = BASE + f"/providers/Microsoft.Resources/deployments/{DEPLOYMENT}?api-version=2022-09-01"
    prior = get(deployment_url, missing=["DeploymentNotFound"])
    deployments = az(["deployment", "group", "list", "--subscription", SUB, "--resource-group", RG])
    require(all(d["properties"]["provisioningState"] in ("Succeeded", "Failed", "Canceled") for d in deployments),
            "Competing/in-progress deployment; stop")
    storage = get(ENV, missing=["ManagedEnvironmentStorageNotFound"])
    if storage:
        verify_storage(storage)
        require(production() == baseline, "Production drift during reconciliation")
        print("ALREADY VERIFIED: uninet-dp-smb / github-keyring / ReadWrite; no write")
        return
    require(prior is None, "Named deployment exists but storage absent; investigate instead of retry")
    template = {
        "$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentTemplate.json#",
        "contentVersion": "1.0.0.0",
        "resources": [{"type": "Microsoft.App/managedEnvironments/storages", "apiVersion": "2024-03-01",
                       "name": "uninet-env/uninet-dp-smb", "properties": {"azureFile": {
                           "accountName": "stuninetdp395259d2",
                           "accountKey": "[listKeys(resourceId('Microsoft.Storage/storageAccounts', 'stuninetdp395259d2'), '2023-05-01').keys[0].value]",
                           "shareName": "github-keyring", "accessMode": "ReadWrite"}}}]
    }
    # Ephemeral template contains only the reviewed expression, never an actual account key.
    with tempfile.TemporaryDirectory(prefix="uninet-dp-registration-") as folder:
        path = Path(folder) / "template.json"
        path.write_text(json.dumps(template), encoding="utf-8")
        args = ["--subscription", SUB, "--resource-group", RG, "--name", DEPLOYMENT,
                "--mode", "Incremental", "--template-file", str(path)]
        az(["deployment", "group", "validate", *args])
        require(production() == baseline, "Production drift before write")
        require(get(ENV, missing=["ManagedEnvironmentStorageNotFound"]) is None, "Registration appeared; stop and reconcile")
        print("PREFLIGHT PASS; VALIDATION PASS; submitting one environment-only deployment", flush=True)
        result = az(["deployment", "group", "create", *args], write=True)
    require(result["properties"]["provisioningState"] == "Succeeded", "Deployment not Succeeded; do not retry")
    verify_storage(get(ENV))
    require(production() == baseline, "Production comparison failed; stop")
    print("ENVIRONMENT STORAGE PASS: " + DEPLOYMENT + "; uninet-dp-smb; ReadWrite")
    print("PRODUCTION METADATA UNCHANGED; no job/execution/Production-key operation")


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        # Fixed errors only; never render command response, account keys, or tokens.
        message = str(error) if isinstance(error, RuntimeError) else "Unexpected response; stop and inspect safely"
        print("STOP: " + message)
        raise SystemExit(1)
