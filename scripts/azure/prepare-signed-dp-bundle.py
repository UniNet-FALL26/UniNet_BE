"""Local versioned template generator. No Azure or registry calls, no signing keys."""
import argparse
import hashlib
import json
import re
from pathlib import Path


def make(image):
    if not re.fullmatch(r"docker\.io/trangtanduoc/uninet-dp-rehearsal@sha256:[a-f0-9]{64}", image):
        raise ValueError("Verified immutable image required")
    results = {}
    for phase in ("seed", "verify"):
        def param(name):
            return "[parameters('" + name + "')]"
        variables = {"SYNTHETIC_RUN_ID": "runId", "SYNTHETIC_CHALLENGE": "challenge", "SYNTHETIC_IMAGE": "image"}
        if phase == "verify":
            variables.update(SYNTHETIC_SEED_EXECUTION="seedExecution", SYNTHETIC_SEED_CHALLENGE="seedChallenge",
                             SYNTHETIC_SEED_PUBLIC_KEY="seedPublicKey", SYNTHETIC_SEED_RECEIPT_DIGEST="seedReceiptDigest")
        environment = [{"name": name, "value": param(value)} for name, value in sorted(variables.items())]
        environment.append({"name": "SYNTHETIC_SIGNING_KEY", "secretRef": "receipt-signing-" + phase})
        guard = "umask 077\nset -eu\nawk '$2 == \"/mnt/uninet/github-keyring\" && $3 == \"cifs\" { ok=1 } END { exit !ok }' /proc/mounts\nexec dotnet DpSignedRehearsal.dll \"$@\""
        results[phase] = {
            "$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentTemplate.json#",
            "contentVersion": "1.0.0.0", "metadata": {"usage": "CONTROLLER_ONLY: signing secret injected over HTTPS in RAM; never deploy this file directly"},
            "parameters": {name: {"type": "string"} for name in sorted({*variables.values(), "syntheticRoot"})},
            "resources": [{"type": "Microsoft.App/jobs", "apiVersion": "2024-03-01", "name": "uninet-dp-rehearsal", "location": "southeastasia",
                "properties": {"environmentId": "/subscriptions/395259d2-88e2-44e1-8d0e-4d0c4973fde7/resourceGroups/rg-uninet-student/providers/Microsoft.App/managedEnvironments/uninet-env",
                    "configuration": {"triggerType": "Manual", "replicaTimeout": 120, "replicaRetryLimit": 0,
                                      "manualTriggerConfig": {"parallelism": 1, "replicaCompletionCount": 1}},
                    "template": {"containers": [{"name": "synthetic-dp", "image": image, "resources": {"cpu": 0.5, "memory": "1Gi"},
                         "command": ["sh"], "args": ["-c", guard, "uninet-signed-mount-guard", "--phase", phase, "--root", param("syntheticRoot")],
                         "env": environment, "volumeMounts": [{"volumeName": "dp-share", "mountPath": "/mnt/uninet/github-keyring"}]}],
                         "volumes": [{"name": "dp-share", "storageType": "AzureFile", "storageName": "uninet-dp-smb",
                                      "mountOptions": "uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1"}]}}}]}
    return results


def write_bundle_metadata(receipt, output):
    if receipt.get("Status") != "REGISTRY_VERIFIED" or receipt.get("User") != "1654:1654" or not receipt.get("AnonymousPull"):
        raise ValueError("Registry proof incomplete")
    templates = make(receipt["FullImage"])
    output.mkdir(parents=True, exist_ok=True)
    hashes = {}
    for phase, value in templates.items():
        path = output / f"DpRehearsal.signed-v1.{phase}.20261127.arm.json"
        if path.exists():
            raise ValueError("Do not overwrite reviewed signed templates")
        path.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")
        hashes[phase] = hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":")).encode()).hexdigest()
    manifest = {"schemaVersion": 1, "image": receipt["FullImage"], "registryVerified": True, "templates": hashes}
    target = output / "signed-dp-bundle.v1.json"
    if target.exists():
        raise ValueError("Manifest exists")
    target.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    return manifest


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--registry-receipt", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    manifest = write_bundle_metadata(json.loads(args.registry_receipt.read_text(encoding="utf-8-sig")), args.output)
    print(json.dumps({"status": "LOCAL_TEMPLATES_READY", "image": manifest["image"], "azureWrites": 0}))
