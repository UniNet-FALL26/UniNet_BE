"""Signed receipt v1 controller. Default is local self-check; Azure execution requires separate approval."""
import argparse
import base64
import copy
import hashlib
import importlib.util
import json
import os
import re
import time
import urllib.request
import uuid
from pathlib import Path
try:
    import signed_dp_receipts as receipts
    from signed_dp_transport import Arm, ReceiptFiles, TransportError
except ImportError:
    print('{"status":"STOP","stage":"LOCAL_DEPENDENCY_CHECK","azureWrites":0}')
    raise SystemExit(1)

HERE = Path(__file__).resolve().parent
SUB = "395259d2-88e2-44e1-8d0e-4d0c4973fde7"
RG = "rg-uninet-student"
BASE = f"/subscriptions/{SUB}/resourceGroups/{RG}"
JOB = BASE + "/providers/Microsoft.App/jobs/uninet-dp-rehearsal"
ENV = BASE + "/providers/Microsoft.App/managedEnvironments/uninet-env"
ACCOUNT = BASE + "/providers/Microsoft.Storage/storageAccounts/stuninetdp395259d2"
API = "?api-version=2024-03-01"
JOURNAL = HERE / "signed-dp-rehearsal.operation.json"
HEALTH = "https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/health"


def need(ok, message):
    if not ok:
        raise RuntimeError(message)


def load():
    manifest = receipts.parse((HERE / "signed-dp-bundle.v1.json").read_bytes())
    image = manifest["image"]
    need(manifest["registryVerified"] is True and re.fullmatch(r"docker\.io/trangtanduoc/uninet-dp-rehearsal@sha256:[a-f0-9]{64}", image), "IMAGE_NOT_VERIFIED")
    templates = {}
    for phase in ("seed", "verify"):
        name = f"DpRehearsal.signed-v1.{phase}.20261127.arm.json"
        value = receipts.parse((HERE / name).read_bytes())
        need(hashlib.sha256(receipts.canonical(value)).hexdigest() == manifest["templates"][phase], "TEMPLATE_FINGERPRINT_MISMATCH")
        need(len(value["resources"]) == 1 and value["resources"][0]["type"] == "Microsoft.App/jobs"
             and value["resources"][0]["name"] == "uninet-dp-rehearsal"
             and value["resources"][0]["properties"]["template"]["containers"][0]["image"] == image, "RESOURCE_SCOPE_MISMATCH")
        templates[phase] = value
    return manifest, templates


def render(value, parameters):
    if isinstance(value, dict):
        return {key: render(item, parameters) for key, item in value.items()}
    if isinstance(value, list):
        return [render(item, parameters) for item in value]
    if isinstance(value, str) and value.startswith("[parameters("):
        match = re.fullmatch(r"\[parameters\('([A-Za-z]+)'\)\]", value)
        need(match is not None and match[1] in parameters, "TEMPLATE_PARAMETER_INVALID")
        return parameters[match[1]]
    return value


class Controller:
    def __init__(self, manifest, templates):
        spec = importlib.util.spec_from_file_location("signed_production_guard", HERE / "cloud-shell-register-dp-storage.py")
        self.guard = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.guard)
        self.manifest, self.templates = manifest, templates
        self.arm = Arm(SUB, BASE, JOB, ACCOUNT)
        self.baseline = None
        self.files = None
        self.stage = "INITIALIZED"
        self.may_write = False
        self.state = None
        self.seen = set()

    def production(self):
        current = self.guard.production()
        if self.baseline is None:
            self.baseline = current
        need(self.baseline == current, "PRODUCTION_DRIFT")

    def list_arm(self, path):
        values, seen = [], set()
        while path:
            path = path.removeprefix("https://management.azure.com")
            need(path not in seen and len(seen) < 100, "PAGINATION_INVALID")
            seen.add(path)
            doc = self.arm.call("GET", path)
            need(isinstance(doc, dict) and isinstance(doc.get("value"), list), "ARM_LIST_SHAPE")
            values.extend(doc["value"])
            path = doc.get("nextLink")
        return values

    def history(self):
        return self.list_arm(JOB + "/executions" + API)

    def no_competing(self):
        rows = self.list_arm(BASE + "/providers/Microsoft.Resources/deployments?api-version=2022-09-01")
        need(all(row["properties"]["provisioningState"] in ("Succeeded", "Failed", "Canceled") for row in rows), "COMPETING_DEPLOYMENT")

    def preflight(self, allow_key_read=False):
        self.stage = "READ_PREFLIGHT"
        need(self.guard.az(["account", "show"])["id"] == SUB, "SUBSCRIPTION_MISMATCH")
        self.production()
        a = self.arm.call("GET", ACCOUNT + "?api-version=2023-05-01")
        need(a["kind"] == "StorageV2" and a["sku"]["name"] == "Standard_LRS" and a["location"] == "southeastasia"
             and a["properties"]["provisioningState"] == "Succeeded" and a["properties"]["minimumTlsVersion"] == "TLS1_2"
             and a["properties"]["supportsHttpsTrafficOnly"] is True and a["properties"]["allowBlobPublicAccess"] is False
             and a["properties"]["allowSharedKeyAccess"] is True, "STORAGE_DRIFT")
        share = self.arm.call("GET", ACCOUNT + "/fileServices/default/shares/github-keyring?api-version=2023-05-01")["properties"]
        need(share["shareQuota"] == 1 and share["enabledProtocols"] == "SMB" and share["accessTier"] == "Hot", "SHARE_DRIFT")
        self.guard.verify_storage(self.arm.call("GET", ENV + "/storages/uninet-dp-smb" + API))
        self.no_competing()
        if allow_key_read:
            self.stage = "EXISTING_STORAGE_LIST_KEYS_READ"
            # Semantic credential read, not key rotation. No SAS/role/identity or credential file created.
            keys = self.arm.call("POST", ACCOUNT + "/listKeys?api-version=2023-05-01")
            self.files = ReceiptFiles(keys["keys"][0]["value"])
            keys = None
            self.stage = "RECEIPT_SHARE_METADATA_READ"
            self.files.capability()  # Authenticated share metadata GET, no production directory listing.
            print("EXISTING_STORAGE_READ_CAPABILITY_VERIFIED", flush=True)
        print("PRODUCTION_AND_EXISTING_STORAGE_PREFLIGHT_PASS", flush=True)
        print(json.dumps({"receiptReadVerified": self.files is not None}), flush=True)

    def save(self):
        path = JOURNAL.with_suffix(".pending")
        fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, "w") as stream:
            json.dump(self.state, stream, indent=2)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(path, JOURNAL)

    def mutation(self, name, method, path, payload=None):
        self.production()
        self.no_competing()
        self.stage = name
        self.state["operations"].append({"operation": name, "outcome": "INTENT_RECONCILE_IF_INTERRUPTED"})
        self.save()
        self.may_write = True
        # Payload, including any synthetic signing secret, is serialized only in HTTPS transport RAM.
        try:
            result = self.arm.call(method, path, payload)
        except TransportError as error:
            # A rejection response is useful evidence, not proof that durable state is absent.
            if error.safe.get('httpStatus'):
                self.state['operations'][-1].update(outcome='HTTP_REJECTED_REQUIRES_RECONCILIATION', safeError=error.safe)
                self.save()
            raise
        self.state["operations"][-1]["outcome"] = "RESPONSE_RECEIVED_REQUIRES_READBACK"
        self.save()
        return result

    def parameters(self, phase):
        s = self.state
        params = {"runId": s["runId"], "challenge": s["phases"][phase]["challenge"],
                  "syntheticRoot": "/mnt/uninet/github-keyring/rehearsal/" + s["runId"], "image": s["image"]}
        if phase == "verify":
            a = s["phases"]["seed"]
            params.update(seedExecution=a["executionId"], seedChallenge=a["challenge"], seedPublicKey=a["publicKey"], seedReceiptDigest=a["receiptDigest"])
        return params

    def payload(self, phase):
        return render(copy.deepcopy(self.templates[phase]["resources"][0]), self.parameters(phase))

    def verify_job(self, actual, phase):
        expected = self.payload(phase)
        need(actual["id"].lower() == JOB.lower() and actual["location"].replace(" ", "").lower() == "southeastasia", "JOB_SCOPE")
        need(not actual.get("identity") or actual["identity"].get("type") == "None", "JOB_IDENTITY")
        p = actual["properties"]
        need(p["provisioningState"] == "Succeeded" and p["environmentId"].lower() == ENV.lower(), "JOB_STATE_OR_ENVIRONMENT")
        cfg = p["configuration"]
        for key, value in expected["properties"]["configuration"].items():
            need(cfg.get(key) == value, "JOB_EXECUTION_POLICY")
        need(not cfg.get("registries") and not cfg.get("ingress") and not cfg.get("scheduleTriggerConfig")
             and not cfg.get("eventTriggerConfig"), "UNEXPECTED_JOB_CONFIGURATION")
        need([x["name"] for x in cfg.get("secrets", [])] == ["receipt-signing-" + phase], "SIGNING_SECRET_NAMES")
        t = p["template"]
        need(not t.get("initContainers") and len(t["containers"]) == 1, "JOB_CONTAINERS")
        need(t["volumes"] == expected["properties"]["template"]["volumes"], "JOB_MOUNT")
        for key, value in expected["properties"]["template"]["containers"][0].items():
            need(t["containers"][0].get(key) == value, "JOB_CONTAINER_READBACK")

    def verify_execution(self, current, phase, name):
        need(current.get("id", "").lower() == (JOB + "/executions/" + name).lower(), "EXECUTION_SCOPE")
        expected = self.payload(phase)["properties"]["template"]["containers"][0]
        actual = current["properties"]["template"]["containers"]
        need(len(actual) == 1, "EXECUTION_CONTAINER_COUNT")
        for key in ("image", "name", "command", "args", "resources", "env"):
            need(actual[0].get(key) == expected[key], "EXECUTION_CONFIG_DRIFT")
        need(not current["properties"]["template"].get("initContainers"), "EXECUTION_INIT_CONTAINER")

    def configure(self, phase, private):
        if phase == "seed":
            need(self.arm.call("GET", JOB + API, missing=True) is None, "JOB_APPEARED_BEFORE_CONFIGURATION")
        else:
            record = self.state["phases"]["seed"]
            need(record.get("verified") is True and record.get("status") == "Succeeded", "SEED_NOT_VERIFIED")
            self.verify_job(self.arm.call("GET", JOB + API), "seed")
            history = self.history()
            need(len(history) == 1 and history[0]["name"] == record["executionId"]
                 and history[0]["properties"]["status"] == "Succeeded", "CONCURRENT_EXECUTION_BEFORE_VERIFY_CONFIGURATION")
        body = self.payload(phase)
        body.pop("type")
        body.pop("name")
        body.pop("apiVersion")
        body["properties"]["configuration"]["secrets"] = [{"name": "receipt-signing-" + phase, "value": receipts.private_value(private)}]
        self.mutation("CONFIGURE_" + phase.upper(), "PUT", JOB + API, body)
        body = None
        deadline = time.monotonic() + 180
        while True:
            job = self.arm.call("GET", JOB + API)
            status = job["properties"]["provisioningState"]
            if status == "Succeeded":
                self.verify_job(job, phase)
                return
            need(status not in ("Failed", "Canceled", "Degraded") and time.monotonic() < deadline, "JOB_CONFIG_NOT_SUCCEEDED")
            time.sleep(5)

    def start(self, phase, previous):
        self.verify_job(self.arm.call("GET", JOB + API), phase)
        rows = self.history()
        need({x["name"] for x in rows} == set(previous) and all(x["properties"]["status"] == "Succeeded" for x in rows), "UNEXPECTED_EXECUTION_HISTORY")
        result = self.mutation("START_" + phase.upper(), "POST", JOB + "/start" + API)
        name = result.get("name", "")
        need(re.fullmatch(r"uninet-dp-rehearsal-[a-z0-9-]{1,80}", name) is not None
             and result.get("id", "").lower() == (JOB + "/executions/" + name).lower(), "START_ID_UNCERTAIN_RECONCILE")
        need(name not in previous, "DUPLICATE_EXECUTION_ID")
        self.state["phases"][phase]["executionId"] = name
        self.save()
        print(phase.upper() + " EXECUTION_ID " + name, flush=True)
        deadline = time.monotonic() + 300
        while True:
            current = self.arm.call("GET", JOB + "/executions/" + name + API)
            self.verify_execution(current, phase, name)
            status = current["properties"]["status"]
            self.state["phases"][phase]["status"] = status
            self.save()
            if status == "Succeeded":
                break
            need(status not in ("Failed", "Stopped", "Degraded", "Canceled") and time.monotonic() < deadline, "EXECUTION_NOT_SUCCEEDED")
            time.sleep(5)
        data = None
        deadline = time.monotonic() + 60
        while data is None:
            data = self.files.read(self.state["runId"], name)
            need(data is not None or time.monotonic() < deadline, "RECEIPT_MISSING_NOT_VERIFIED")
            if data is None:
                time.sleep(5)
        record = self.state["phases"][phase]
        expected_context = dict(runId=self.state["runId"], phase=phase, challenge=record["challenge"], executionId=name,
                                imageDigest=self.state["image"], seedReceiptDigest="" if phase == "seed" else self.state["phases"]["seed"]["receiptDigest"])
        payload, digest = receipts.verify(data, record["publicKey"], expected_context, self.seen)
        if phase == "verify":
            need(payload["artifactManifestDigest"] == self.state["phases"]["seed"]["manifestDigest"], "PERSISTED_MANIFEST_MISMATCH")
            need(payload["processInstanceId"] != self.state["phases"]["seed"]["processInstanceId"], "PROCESS_INSTANCE_REUSED")
        names = self.files.names(self.state["runId"])
        need(names == {x + ".json" for x in [*previous, name]}, "DUPLICATE_OR_PARTIAL_RECEIPTS")
        need({x["name"] for x in self.history()} == set(previous) | {name}, "CONCURRENT_EXECUTION")
        self.production()
        record.update(receiptDigest=digest, manifestDigest=payload["artifactManifestDigest"], processInstanceId=payload["processInstanceId"], verified=True)
        self.save()
        print(phase.upper() + " SIGNED_RECEIPT_PASS", flush=True)
        return name

    def execute(self, allow_key_read=False):
        need(not JOURNAL.exists(), "JOURNAL_EXISTS_INSPECT_ONLY")
        need(not (HERE / "uninet-dp-rehearsal.receipt.json").exists(), "LEGACY_RECEIPT_REQUIRES_RECONCILIATION")
        self.preflight(allow_key_read)
        need(self.files is not None, "RECEIPT_READ_NOT_AUTHORIZED")
        need(self.arm.call("GET", JOB + API, missing=True) is None, "EXISTING_JOB_REQUIRES_RECONCILIATION")
        for phase in ("seed", "verify"):
            old = BASE + "/providers/Microsoft.Resources/deployments/uninet-dp-synthetic-" + phase + "-20261127?api-version=2022-09-01"
            need(self.arm.call("GET", old, missing=True) is None, "LEGACY_DEPLOYMENT_REQUIRES_RECONCILIATION")
        keys = {phase: receipts.new_key() for phase in ("seed", "verify")}
        self.state = {"schemaVersion": 1, "runId": uuid.uuid4().hex, "image": self.manifest["image"], "operations": [],
                      "phases": {phase: {"challenge": os.urandom(32).hex(), "publicKey": keys[phase][1]} for phase in keys}}
        fd = os.open(JOURNAL, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
        os.close(fd)
        self.save()
        self.configure("seed", keys["seed"][0])
        a = self.start("seed", [])
        keys["seed"] = None
        self.verify_job(self.arm.call("GET", JOB + API), "seed")
        self.configure("verify", keys["verify"][0])
        b = self.start("verify", [a])
        need(a != b, "EXECUTION_IDS_EQUAL")
        keys.clear()
        self.production()
        with urllib.request.urlopen(HEALTH, timeout=15) as health:
            need(health.status == 200, "HEALTH_NOT_200")
        self.state["overall"] = "PASS"
        self.save()
        print("SIGNED_SYNTHETIC_REHEARSAL_PASS; Production metadata unchanged; health 200")

    def inspect(self, allow_key_read=False):
        self.preflight(allow_key_read)
        self.stage = 'INSPECT_JOB_READ'
        print(json.dumps({"journalExists": JOURNAL.exists(), "legacyReceiptExists": (HERE / "uninet-dp-rehearsal.receipt.json").exists()}))
        job = self.arm.call("GET", JOB + API, missing=True)
        print(json.dumps({"jobExists": job is not None, "executionCount": len(self.history()) if job else None}))
        if JOURNAL.exists():
            self.state = receipts.parse(JOURNAL.read_bytes())
            verified = {}
            need(set(self.state["phases"]) == {"seed", "verify"}, "INSPECT_PHASES_INVALID")
            for phase in ("seed", "verify"):
                record = self.state["phases"][phase]
                name = record.get("executionId")
                if name and self.files:
                    self.stage = 'INSPECT_' + phase.upper() + '_RECEIPT_READ'
                    data = self.files.read(self.state["runId"], name)
                    need(data is not None, "RECEIPT_MISSING")
                    if phase == "verify":
                        need("seed" in verified, "INSPECT_SEED_CHAIN_MISSING")
                    context = dict(runId=self.state["runId"], phase=phase, challenge=record["challenge"], executionId=name,
                                   imageDigest=self.state["image"], seedReceiptDigest="" if phase == "seed" else verified["seed"][1])
                    payload, digest = receipts.verify(data, record["publicKey"], context)  # idempotent read; no consume/write.
                    need(not record.get("receiptDigest") or record["receiptDigest"] == digest, "INSPECT_RECEIPT_BYTES_CHANGED")
                    if phase == "verify":
                        need(payload["artifactManifestDigest"] == verified["seed"][0]["artifactManifestDigest"]
                             and payload["processInstanceId"] != verified["seed"][0]["processInstanceId"], "INSPECT_MANIFEST_OR_PROCESS_CHAIN")
                    verified[phase] = (payload, digest)
                    current = self.arm.call("GET", JOB + "/executions/" + name + API)
                    self.verify_execution(current, phase, name)
                    need(current["properties"]["status"] == "Succeeded", "INSPECT_EXECUTION_NOT_SUCCEEDED")
                    print(phase.upper() + " EXISTING_SIGNED_RECEIPT_VERIFIED; NO_RESUME")
            if self.files:
                expected_names = {p["executionId"] + ".json" for p in self.state["phases"].values() if p.get("executionId")}
                if not expected_names:
                    self.pre_execution_absence()
                    self.stage = 'INSPECT_PRE_EXECUTION_RECEIPT_DIRECTORY'
                    names = self.files.names(self.state['runId'], allow_missing=True)
                    need(names is None or names == set(), 'INSPECT_UNEXPECTED_RECEIPTS')
                    print('PRE_EXECUTION_RECEIPTS_ABSENT_OR_EMPTY; NO_REPLAY; PUT_OUTCOME_REQUIRES_ACTIVITY_EVIDENCE')
                else:
                    self.stage = 'INSPECT_RECEIPT_DIRECTORY'
                    need(self.files.names(self.state["runId"]) == expected_names, "INSPECT_UNEXPECTED_RECEIPTS")

    def pre_execution_absence(self):
        """Read-only, narrow missing-namespace allowance. Never authorizes replay or modifies journal."""
        need(set(self.state.get('phases', {})) == {'seed', 'verify'}
             and re.fullmatch('[a-f0-9]{32}', self.state.get('runId', '')) is not None
             and all(not any(key in p for key in ('executionId', 'verified', 'receiptDigest', 'status'))
                     for p in self.state['phases'].values())
             and len(self.state.get('operations', [])) == 1
             and self.state['operations'][0].get('operation') == 'CONFIGURE_SEED'
             and self.state['operations'][0].get('outcome') in ('INTENT_RECONCILE_IF_INTERRUPTED',
                 'HTTP_REJECTED_REQUIRES_RECONCILIATION', 'RESPONSE_RECEIVED_REQUIRES_READBACK'),
             'PRE_EXECUTION_STATE_NOT_VERIFIED')
        self.production()
        self.no_competing()
        need(self.arm.call('GET', JOB + API, missing=True) is None, 'JOB_EXISTS_RECONCILE_EXECUTIONS')
        for phase in ('seed', 'verify'):
            old = BASE + '/providers/Microsoft.Resources/deployments/uninet-dp-synthetic-' + phase + '-20261127?api-version=2022-09-01'
            need(self.arm.call('GET', old, missing=True) is None, 'LEGACY_DEPLOYMENT_REQUIRES_RECONCILIATION')


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    modes = p.add_mutually_exclusive_group()
    modes.add_argument("--inspect", action="store_true")
    modes.add_argument("--capabilities", action="store_true")
    modes.add_argument("--execute", action="store_true")
    p.add_argument("--allow-existing-storage-key-read", action="store_true")
    p.add_argument("--approve-synthetic-job-secrets", action="store_true")
    args = p.parse_args()
    controller = None
    try:
        manifest, templates = load()
        if not any((args.inspect, args.capabilities, args.execute)):
            print("LOCAL_SIGNED_BUNDLE_SELF_CHECK_PASS; AZURE_CALLS_NONE")
        else:
            controller = Controller(manifest, templates)
            if args.execute:
                need(args.approve_synthetic_job_secrets, "LIVE_EXECUTION_AND_SECRET_APPROVAL_REQUIRED")
                controller.execute(args.allow_existing_storage_key_read)
            elif args.capabilities:
                controller.preflight(args.allow_existing_storage_key_read)
            else:
                controller.inspect(args.allow_existing_storage_key_read)
    except (Exception, KeyboardInterrupt) as error:
        category = str(error) if isinstance(error, (RuntimeError, receipts.ReceiptError, TransportError)) and re.fullmatch(r"[A-Z0-9_]{1,100}", str(error)) else "UNEXPECTED_RESPONSE_OR_INTERRUPTION"
        print(json.dumps({"status": "STOP", "stage": controller.stage if controller else "LOCAL_LOAD", "exceptionType": type(error).__name__,
                          "category": category, "safeError": error.safe if isinstance(error, TransportError) else {},
                          "writeMayHaveBeenSubmitted": controller.may_write if controller else False, "journalExists": JOURNAL.exists()}))
        if controller and controller.baseline:
            try:
                controller.production()
                print("FINAL_PRODUCTION_METADATA_UNCHANGED")
            except Exception:
                print("FINAL_PRODUCTION_METADATA_NOT_VERIFIED")
        raise SystemExit(1)
