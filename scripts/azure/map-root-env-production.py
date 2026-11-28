"""Read root .env in RAM and emit names/statuses only; never accesses Azure or E2E files."""
import argparse
import datetime
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ALIASES = {
    "PAYOS_CLIENT_ID": "PayOS:ClientId",
    "PAYOS_API_KEY": "PayOS:ApiKey",
    "PAYOS_CHECKSUM_KEY": "PayOS:ChecksumKey",
    "LIVEKIT_URL": "LiveKit:Url",
    "LIVEKIT_API_KEY": "LiveKit:ApiKey",
    "LIVEKIT_API_SECRET": "LiveKit:ApiSecret",
}
MISSING_INPUTS = {
    "LiveKit": ["LiveKit:Url", "LiveKit:ApiKey", "LiveKit:ApiSecret"],
    "Firebase": ["Firebase:ServiceAccountJson", "Firebase:ServiceAccountPath"],
    "Google": ["Google:ClientIds:0"],
    "Assessor": ["AssessorOnboarding:CompanyName", "AssessorOnboarding:CompanyAddress",
                 "AssessorOnboarding:CompanyTaxCode", "AssessorOnboarding:RepresentativeName",
                 "AssessorOnboarding:RepresentativePosition", "AssessorOnboarding:CompanyEmail",
                 "AssessorOnboarding:CompanyPhone", "AssessorOnboarding:StoragePath",
                 "AssessorOnboarding:FontPath"],
}
STAGED = {
    "Cloudinary:CloudName": "uninet-cloudinary-cloudname-20261127p1",
    "Cloudinary:ApiKey": "uninet-cloudinary-apikey-20261127p1",
    "Cloudinary:ApiSecret": "uninet-cloudinary-apisecret-20261127p1",
}


def read_root():
    values, duplicates = {}, set()
    for raw in (ROOT / ".env").read_text(encoding="utf-8-sig").splitlines():
        line = raw.strip()
        if not line or line.startswith("#"):
            continue
        if line.startswith("export "):
            line = line[7:].lstrip()
        if "=" not in line:
            continue
        name, value = line.split("=", 1)
        name, value = name.strip(), value.strip()
        if not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", name):
            continue
        if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
            value = value[1:-1]
        folded = name.casefold()
        if folded in values:
            duplicates.add(name)
        values[folded] = (name, value)
    return values, sorted(duplicates)


def find_contract(key, contract):
    for item in contract:
        pattern = re.escape(item["key"])
        pattern = pattern.replace(re.escape("{index}"), r"\d+")
        pattern = pattern.replace(re.escape("{name}"), r"[^:]+")
        if re.fullmatch(pattern, key, re.I):
            return item
    return None


def build(snapshot, reconciliation):
    inventory = json.loads((ROOT / "docs/azure/UNINET_ENV_CONFIGURATION_INVENTORY_20261127.json").read_text(encoding="utf-8-sig"))
    values, duplicates = read_root()
    entries = snapshot.get("app", {}).get("containers", [{}])[0].get("env", [])
    deployed = {x["name"].casefold(): x for x in entries}
    secret_names = set(snapshot.get("app", {}).get("secretNames", []))
    verified = {x["name"] for x in reconciliation.get("newSecretChecks", [])
                if x.get("exists") and x.get("matchesLocal")}
    rows = []
    for name, value in values.values():
        key = ALIASES.get(name, name.replace("__", ":"))
        item = find_contract(key, inventory["contract"])
        target = key.replace(":", "__") if item else None
        current = deployed.get((target or "").casefold())
        staged = STAGED.get(key)
        if key.startswith(("ConnectionStrings:", "Jwt:")):
            decision = "PRESERVE_AZURE_CREDENTIAL_DO_NOT_REPLACE_FROM_ROOT"
        elif key.startswith(("GitHub:", "GitHubApp:", "AssessorOnboarding:")):
            decision = "PREPARE_ONLY_DEPENDENCIES_AND_ROOT_VALUE_REVIEW"
        elif key.startswith("GitHubSync:") or key in ("BackgroundWorkers:Enabled", "VerificationWorker:Enabled"):
            decision = "PRESERVE_AZURE_OFF_NO_FEATURE_ACTIVATION"
        elif key in STAGED:
            decision = "PERSISTED_UNBOUND_NO_REPLAY"
        elif key.startswith("Gemini:"):
            decision = "STAGING_BLOCKED_BY_PRIOR_CONTROLLER_RECONCILIATION"
        elif key.startswith(("PayOS:", "Payments:")):
            decision = "ALIAS_MAPPING_CONFIRMED_PROVIDER_AND_REDIRECT_GATES_REMAIN"
        elif item:
            decision = "PROPOSE_ONLY_NO_RUNTIME_WRITE"
        else:
            decision = "UNRECOGNIZED_DO_NOT_DEPLOY"
        secret = bool(re.search(r"(?:ApiKey|ApiSecret|ClientSecret|ChecksumKey|Password|WebhookSecret|^Jwt:Key$|^ConnectionStrings:|PrivateKeyPem|ServiceAccountJson)", key, re.I))
        suitability = "CONDITIONAL_NOT_ESTABLISHED_BY_PRESENCE"
        if key.endswith(("CallbackUrl", "ReturnTargets:web")):
            suitability = "REVIEW_ROOT_URL_KEEP_EXISTING_AZURE_CALLBACK_NO_AUTOMATIC_COPY"
        elif key.endswith(("Path", "Directory")) and re.match(r"^[A-Za-z]:[\\/]", value):
            suitability = "WINDOWS_PATH_NOT_DEPLOYABLE_AS_LINUX_PATH"
        elif key.startswith("Payments:") and "Url" in key:
            suitability = "EXPLICIT_RETURN_CANCEL_FLOW_DECISION_REQUIRED"
        rows.append({
            "rootVariable": name, "canonicalKey": key if item else None,
            "azureEnvironmentVariable": target, "aliasRenameRequired": bool(target and target.casefold() != name.casefold()),
            "sensitivity": "SECRET" if secret else "NON_SECRET_OR_CREDENTIAL_METADATA",
            "rootStatus": "ROOT_ENV_PRESENT" if value else "ROOT_ENV_MISSING",
            "source": item.get("sources", []) if item else [],
            "requiredCondition": item.get("required") if item else None,
            "productionSuitability": suitability, "azureEnvBound": bool(current),
            "azureSecretStaged": bool(staged and staged in secret_names),
            "stagedValueMatchesRoot": bool(staged and staged in verified),
            "stagedSecretName": staged if staged in secret_names else None,
            "runtimeBindingMatchesRoot": "NOT_COMPARED_FOR_SECRET_OR_PROTECTED_SETTINGS",
            "decision": decision,
        })
    missing = []
    for group, keys in MISSING_INPUTS.items():
        for key in keys:
            names = [key.replace(":", "__"), *(alias for alias, canonical in ALIASES.items() if canonical == key)]
            present = any(values.get(n.casefold(), (None, ""))[1] for n in names)
            missing.append({"group": group, "canonicalKey": key, "rootStatus": "ROOT_ENV_PRESENT" if present else "ROOT_ENV_MISSING",
                            "status": "PRESENT_REQUIRES_REVIEW" if present else "BLOCKED_MISSING_ROOT_ENV_CREDENTIAL" if group != "Assessor" else "BLOCKED_MISSING_ROOT_ENV_BUSINESS_OR_STORAGE_CONFIGURATION",
                            "alternativeFamily": group == "Firebase"})
    return {"schemaVersion": 1, "generatedAtUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
            "credentialSource": "ROOT .env ONLY", "e2eCredentialSourcesUsed": False,
            "azureSnapshotTimestamp": snapshot.get("timestampUtc"), "rootVariableCount": len(rows),
            "duplicateNamesLastOccurrenceWins": duplicates, "secretValuesIncluded": False, "azureWrites": 0,
            "historicalControllerFailureCause": "NOT_CONFIRMED_DIAGNOSTIC_CONTEXT_NOT_PRESERVED",
            "newSecretStagingPermittedByThisMapping": False, "rootVariables": rows, "missingInputs": missing}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--azure-snapshot", required=True, type=Path)
    parser.add_argument("--reconciliation", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    snapshot = json.loads(args.azure_snapshot.read_text(encoding="utf-8-sig"))
    if snapshot.get("azureMetadataVerdict") != "VERIFIED":
        raise RuntimeError("VERIFIED_AZURE_SNAPSHOT_REQUIRED")
    result = build(snapshot, json.loads(args.reconciliation.read_text(encoding="utf-8-sig")))
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(json.dumps({"rootVariables": result["rootVariableCount"], "unrecognized": sum(x["canonicalKey"] is None for x in result["rootVariables"]), "secretValuesIncluded": False, "azureWrites": 0}))


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        # Never print exception messages; parser/file/provider errors could contain sensitive text.
        print(json.dumps({"status": "STOP", "exceptionType": type(error).__name__, "rawErrorWithheld": True}))
        raise SystemExit(1)
