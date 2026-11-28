"""Synthetic-only Cloud Shell runner. No automatic resume, start retry or cleanup.

Upload alongside cloud-shell-register-dp-storage.py and both reviewed portal ARM
templates. The registration helper is imported for READ guards; its main is never run.
"""
import argparse
import hashlib
import importlib.util
import json
import os
import re
import subprocess
import tempfile
import time
import urllib.request
from pathlib import Path

HERE = Path(__file__).resolve().parent
SUB = "395259d2-88e2-44e1-8d0e-4d0c4973fde7"
RG = "rg-uninet-student"
BASE = f"https://management.azure.com/subscriptions/{SUB}/resourceGroups/{RG}"
JOB_ID = BASE + "/providers/Microsoft.App/jobs/uninet-dp-rehearsal"
ENV_ID = BASE + "/providers/Microsoft.App/managedEnvironments/uninet-env"
JOB_RESOURCE = JOB_ID.removeprefix("https://management.azure.com")
ENV_RESOURCE = ENV_ID.removeprefix("https://management.azure.com")
API = "?api-version=2024-03-01"
IMAGE = "docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:7b9a80658cae3b04a97236803c84a0a5f2f0d5f82f33d513e9b8b8cfcdcc928e"
ROOT = "/mnt/uninet/github-keyring/rehearsal/synthetic-20261126-transport-resume"
MOUNT = "uid=1654,gid=1654,dir_mode=0700,file_mode=0600,vers=3.1.1,nosharesock,cache=strict,actimeo=1"
HASHES = {"seed": "9476c40fd2008f2bbacffbc68710e1a2191f5e9f50810414ca053178c1c64596",
          "verify": "0adcbfaebdab94bb842da4668e3a1e7ea5d541e51a3be986f05a67cfac677a99"}
RECEIPT = HERE / "uninet-dp-rehearsal.receipt.json"
HEALTH = "https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io/health"


class RunnerError(RuntimeError):
    def __init__(self, category):
        super().__init__(category)
        self.category = category


def object_value(value):
    if not isinstance(value, dict):
        raise RunnerError("RESPONSE_SHAPE_INVALID")
    return value


def error_diagnostic(error, runner=None, stage="BOOTSTRAP"):
    category = getattr(error, "category", None)
    if category is None:
        category = {KeyError: "RESPONSE_FIELD_MISSING", AttributeError: "RESPONSE_SHAPE_INVALID",
                    TypeError: "RESPONSE_TYPE_INVALID", json.JSONDecodeError: "JSON_INVALID",
                    FileNotFoundError: "LOCAL_FILE_MISSING", FileExistsError: "LOCAL_STATE_EXISTS",
                    PermissionError: "LOCAL_ACCESS_DENIED", KeyboardInterrupt: "INTERRUPTED"}.get(type(error),
                    "SAFETY_GUARD_REJECTED" if isinstance(error, RuntimeError) else "UNEXPECTED_EXCEPTION")
        if isinstance(error, RuntimeError) and str(error).startswith(("Write outcome uncertain", "Write rejected/uncertain")):
            category = "WRITE_OUTCOME_UNCERTAIN_OR_REJECTED"
        elif isinstance(error, RuntimeError) and str(error).startswith(("Azure read/validation failed", "Read timed out/unavailable")):
            category = "AZURE_READ_OR_VALIDATION_UNAVAILABLE"
    return {"stage": runner.stage if runner else stage, "exceptionType": type(error).__name__,
            "category": category,
            "writeMayHaveBeenSubmitted": runner.write_may_have_been_submitted if runner else False,
            "receiptExists": RECEIPT.exists()}


def require(ok, message):
    if not ok:
        raise RuntimeError(message)


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"))


def load_templates():
    templates = {}
    for phase in ("seed", "verify"):
        value = json.loads((HERE / f"DpRehearsal.{phase}.20261126.portal.arm.json").read_text(encoding="utf-8-sig"))
        require(hashlib.sha256(canonical(value).encode()).hexdigest() == HASHES[phase], "Reviewed template fingerprint mismatch")
        require(len(value["resources"]) == 1, "Unexpected template scope")
        resource = value["resources"][0]
        require(resource["type"] == "Microsoft.App/jobs" and resource["name"] == "uninet-dp-rehearsal", "Wrong job resource")
        require(resource["properties"]["environmentId"].lower() == ENV_RESOURCE.lower(), "Wrong environment")
        container = resource["properties"]["template"]["containers"][0]
        require(container["image"] == IMAGE and container["args"][4] == phase
                and container["args"][6] == ROOT, "Image/phase/namespace mismatch")
        templates[phase] = value
    return templates


def load_guard():
    spec = importlib.util.spec_from_file_location("uninet_dp_registration_guard", HERE / "cloud-shell-register-dp-storage.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    require(module.SUB == SUB and module.RG == RG, "Guard target mismatch")
    return module


class Runner:
    def __init__(self, guard, templates):
        self.guard = guard
        self.templates = templates
        self.baseline = None
        self.state = {"image": IMAGE, "job": "uninet-dp-rehearsal", "operations": [], "executions": {}}
        self.workspace = None
        self.log_schema = None
        self.stage = "INITIALIZED"
        self.write_may_have_been_submitted = False

    def passed(self, stage):
        print(stage + "_PASS", flush=True)

    def save(self):
        # Safe metadata only. State is written before each write; never raw logs, payloads or keys.
        temp = RECEIPT.with_suffix(".tmp")
        fd = os.open(temp, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, "w") as stream:
            json.dump(self.state, stream, indent=2)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(temp, RECEIPT)

    def az(self, args, write=False, raw=False, timeout=45):
        if write:
            self.write_may_have_been_submitted = True
        try:
            result = subprocess.run(["az", *args, "--subscription", SUB, "--only-show-errors", "-o", "json"],
                                    capture_output=True, text=True, timeout=timeout,
                                    env={**os.environ, "AZURE_EXTENSION_USE_DYNAMIC_INSTALL": "no"})
        except (OSError, subprocess.TimeoutExpired):
            raise RuntimeError("Write outcome uncertain; inspect receipt and ARM, do not rerun" if write else "Read timed out/unavailable") from None
        if result.returncode:
            raise RuntimeError("Write rejected/uncertain; inspect receipt and ARM, do not rerun" if write else "Azure read/validation failed; response withheld")
        try:
            return result.stdout if raw else (json.loads(result.stdout) if result.stdout.strip() else None)
        except ValueError:
            raise RuntimeError("Response unreadable; no operation retry") from None

    def get(self, url, missing=None):
        require(url.startswith(BASE + "/"), "ARM read outside approved RG")
        return self.guard.get(url, missing=missing)

    def listing(self, url):
        rows = []
        visited = set()
        while url:
            require(url not in visited and len(visited) < 100, "Invalid/unbounded ARM pagination")
            visited.add(url)
            doc = object_value(self.get(url))
            if not isinstance(doc.get("value"), list) or not all(isinstance(row, dict) for row in doc["value"]):
                raise RunnerError("ARM_PAGE_SHAPE_INVALID")
            rows.extend(doc["value"])
            url = doc.get("nextLink")
            if url is not None and not isinstance(url, str):
                raise RunnerError("ARM_PAGINATION_INVALID")
        return rows

    def executions(self):
        return self.listing(JOB_ID + "/executions" + API)

    def check_production(self):
        current = self.guard.production()
        if self.baseline is None:
            self.baseline = current
        require(current == self.baseline, "Production metadata drift; stop")

    def no_deployments(self):
        rows = self.listing(BASE + "/providers/Microsoft.Resources/deployments?api-version=2022-09-01")
        require(all(d["properties"]["provisioningState"] in ("Succeeded", "Failed", "Canceled") for d in rows),
                "Competing deployment; stop")

    def storage(self):
        account = self.get(BASE + "/providers/Microsoft.Storage/storageAccounts/stuninetdp395259d2?api-version=2023-05-01")
        p = account["properties"]
        require(account["kind"] == "StorageV2" and account["sku"]["name"] == "Standard_LRS"
                and account["location"] == "southeastasia" and p["provisioningState"] == "Succeeded"
                and p["minimumTlsVersion"] == "TLS1_2" and p["supportsHttpsTrafficOnly"] is True
                and p["allowBlobPublicAccess"] is False and p["allowSharedKeyAccess"] is True, "Account drift")
        share = self.get(BASE + "/providers/Microsoft.Storage/storageAccounts/stuninetdp395259d2/fileServices/default/shares/github-keyring?api-version=2023-05-01")["properties"]
        require(share["enabledProtocols"] == "SMB" and share["accessTier"] == "Hot" and share["shareQuota"] == 1, "Share drift")
        self.guard.verify_storage(self.get(ENV_ID + "/storages/uninet-dp-smb" + API))

    def verify_job(self, job, phase):
        expected = self.templates[phase]["resources"][0]
        require(job["id"].lower() == JOB_RESOURCE.lower() and job["location"].replace(" ", "").lower() == "southeastasia", "Wrong job identity/region")
        require(not job.get("identity") or job["identity"].get("type", "None") == "None", "Unexpected job identity")
        p = job["properties"]
        require(p.get("provisioningState") == "Succeeded", "Job not provisioned Succeeded")
        require(p.get("environmentId", "").lower() == ENV_RESOURCE.lower(), "Wrong job environment")
        config = p["configuration"]
        for key, value in expected["properties"]["configuration"].items():
            require(config.get(key) == value, "Job execution policy mismatch")
        require(not config.get("secrets") and not config.get("registries") and not config.get("ingress")
                and not config.get("scheduleTriggerConfig") and not config.get("eventTriggerConfig"), "Unexpected job credentials/ingress/trigger")
        template = p["template"]
        require(not template.get("initContainers") and len(template["containers"]) == 1, "Unexpected containers")
        require(template.get("volumes") == expected["properties"]["template"]["volumes"], "Mount definition mismatch")
        container = template["containers"][0]
        for key, value in expected["properties"]["template"]["containers"][0].items():
            require(container.get(key) == value, "Actual image/command/resources/mount mismatch")
        require(not container.get("env") and not container.get("probes"), "Unexpected job env/probes")

    def intent(self, operation):
        self.stage = "WRITE_INTENT_" + operation.upper().replace("-", "_")
        self.state["operations"].append({"operation": operation, "outcome": "INTENT_RECONCILE_IF_INTERRUPTED"})
        self.save()

    def deploy(self, phase):
        self.stage = "DEPLOY_" + phase.upper() + "_RECONCILIATION"
        name = "uninet-dp-synthetic-" + phase + "-20261127"
        prior = self.get(BASE + "/providers/Microsoft.Resources/deployments/" + name + "?api-version=2022-09-01",
                         missing=["DeploymentNotFound"])
        require(prior is None, "Named synthetic deployment exists; use --inspect, no automatic redeploy")
        self.no_deployments()
        with tempfile.TemporaryDirectory(prefix="uninet-dp-synthetic-") as folder:
            path = Path(folder) / "template.json"
            path.write_text(json.dumps(self.templates[phase]), encoding="utf-8")
            args = ["--resource-group", RG, "--name", name, "--mode", "Incremental", "--template-file", str(path)]
            self.stage = "DEPLOY_" + phase.upper() + "_VALIDATION"
            self.az(["deployment", "group", "validate", *args], timeout=120)
            self.check_production()
            self.storage()
            self.no_deployments()
            if phase == "verify":
                self.verify_job(self.get(JOB_ID + API), "seed")
                recorded = self.state["executions"]["seed"]
                require(recorded.get("safeChecks") == "PASS", "Seed safe checks missing")
                history = self.executions()
                require(len(history) == 1 and history[0]["name"] == recorded["name"]
                        and history[0]["properties"]["status"] == "Succeeded", "Seed history changed")
            else:
                require(self.get(JOB_ID + API, missing=["ResourceNotFound"]) is None,
                        "Job appeared during validation; reconcile before deploy")
            self.intent("deploy-" + phase)
            result = self.az(["deployment", "group", "create", *args], write=True, timeout=300)
        require(result["properties"]["provisioningState"] == "Succeeded" and result["properties"]["mode"] == "Incremental",
                "Deployment not Succeeded/Incremental; stop")
        self.verify_job(self.get(JOB_ID + API), phase)
        self.state["operations"][-1]["outcome"] = "SUCCEEDED_READBACK_VERIFIED"
        self.save()

    def log_api(self, query=None, metadata=False):
        require(self.workspace and re.fullmatch(r"[a-fA-F0-9-]{36}", self.workspace), "Workspace missing")
        url = f"https://api.loganalytics.io/v1/workspaces/{self.workspace}/" + ("metadata" if metadata else "query")
        if metadata:
            return object_value(self.az(["rest", "--method", "get", "--url", url,
                                         "--resource", "https://api.loganalytics.io"]))
        with tempfile.TemporaryDirectory(prefix="uninet-dp-logquery-") as folder:
            path = Path(folder) / "query.json"
            path.write_text(json.dumps({"query": query}), encoding="utf-8")
            result = object_value(self.az(["rest", "--method", "post", "--url", url,
                                           "--resource", "https://api.loganalytics.io", "--body", "@" + str(path)]))
        if result.get("error") or not isinstance(result.get("tables"), list):
            raise RunnerError("LOG_QUERY_ERROR_OR_SHAPE_INVALID")
        return result

    @staticmethod
    def query_rows(result, column):
        rows = []
        result = object_value(result)
        tables = result.get("tables")
        if result.get("error") or not isinstance(tables, list):
            raise RunnerError("LOG_QUERY_ERROR_OR_SHAPE_INVALID")
        for table in tables:
            table = object_value(table)
            columns = table.get("columns")
            if not isinstance(columns, list) or not isinstance(table.get("rows"), list):
                raise RunnerError("LOG_QUERY_TABLE_SHAPE_INVALID")
            names = [object_value(c).get("name") for c in columns]
            if column in names:
                index = names.index(column)
                for row in table["rows"]:
                    if not isinstance(row, list) or len(row) != len(columns):
                        raise RunnerError("LOG_QUERY_ROW_SHAPE_INVALID")
                    rows.append(row[index])
        if not any(column in [c.get("name") for c in t["columns"]] for t in tables):
            raise RunnerError("LOG_QUERY_COLUMN_MISSING")
        return rows

    @staticmethod
    def select_log_schema(metadata):
        # Only known Microsoft schemas; actual table/column presence must be confirmed.
        tables = object_value(metadata).get("tables")
        if not isinstance(tables, list):
            raise RunnerError("LOG_METADATA_SHAPE_INVALID")
        schemas = [("ContainerAppConsoleLogs_CL", "ContainerJobName_s", "ContainerGroupName_s", "ContainerName_s", "Log_s"),
                   ("ContainerAppConsoleLogs_CL", "JobName_s", "ContainerGroupName_s", "ContainerName_s", "Log_s"),
                   ("ContainerAppConsoleLogs", "JobName", "ContainerGroupName", "ContainerName", "Log")]
        for schema in schemas:
            for table in tables:
                table = object_value(table)
                if table.get("name") == schema[0]:
                    columns = table.get("columns")
                    if not isinstance(columns, list):
                        raise RunnerError("LOG_METADATA_SHAPE_INVALID")
                    names = {object_value(c).get("name") for c in columns}
                    if {"TimeGenerated", *schema[1:]} <= names:
                        return schema
        raise RunnerError("LOG_SCHEMA_NOT_AVAILABLE")

    def build_log_query(self, execution):
        require(re.fullmatch(r"uninet-dp-rehearsal-[a-z0-9-]+", execution), "Invalid execution filter")
        require(self.log_schema is not None, "Log schema not verified")
        table, job, group, container, log = self.log_schema
        return (f"{table} | where TimeGenerated > ago(1d) "
                f"| where {job} == 'uninet-dp-rehearsal' AND "
                f"({group} == '{execution}' OR {group} startswith '{execution}-') "
                f"| where {container} == 'synthetic-dp' "
                f"| project SafeLog={log} | take 200")

    def query_logs(self, execution):
        result = self.log_api(self.build_log_query(execution))
        lines = []
        for value in self.query_rows(result, "SafeLog"):
            if not isinstance(value, str):
                raise RunnerError("LOG_ROW_TYPE_INVALID")
            lines.append(value)
        return lines

    @staticmethod
    def log_checks(lines, phase):
        cifs = passed = False
        for line in lines:
            try:
                text = str(line)
                start = text.find("{")
                if start < 0:
                    continue
                obj, _ = json.JSONDecoder().raw_decode(text[start:])
                require(obj.get("Status") != "FAIL", "Synthetic FAIL log; do not retry")
                cifs |= obj == {"CifsMountVerified": True}
                expected = {"Status": "PASS", "Phase": phase, "SyntheticOnly": True, "ReadWriteCreate": True,
                            "PersistedPayloadVerified": phase == "verify", "LinuxUidGidAndModesVerified": True,
                            "WindowsProcessFixture": False, "ProductionDataUsed": False, "KeyMaterialLogged": False}
                passed |= obj == expected
            except (ValueError, TypeError, AttributeError):
                continue
        return cifs and passed

    def run_execution(self, phase, expected_previous):
        self.stage = "EXECUTION_" + phase.upper() + "_RECONCILIATION"
        self.verify_job(self.get(JOB_ID + API), phase)
        history = self.executions()
        require({x["name"] for x in history} == set(expected_previous), "Unexpected execution history; no new start")
        require(all(x["properties"]["status"] == "Succeeded" for x in history), "Prior execution not Succeeded")
        self.check_production()
        self.no_deployments()
        self.intent("start-" + phase)
        # Default execution uses the verified complete job template. No latest-job selection or retry.
        result = self.az(["rest", "--method", "post", "--url", JOB_ID + "/start" + API], write=True)
        execution = result.get("name", "")
        require(re.fullmatch(r"uninet-dp-rehearsal-[a-z0-9-]+", execution) is not None, "Start response ID invalid; reconcile, no retry")
        require(result.get("id", "").lower() == (JOB_RESOURCE + "/executions/" + execution).lower(), "Start response scope invalid")
        self.state["executions"][phase] = {"name": execution, "status": "START_ACCEPTED"}
        self.state["operations"][-1]["outcome"] = "ACCEPTED_ID_RECORDED"
        self.save()
        print(f"{phase.upper()} EXECUTION ID: {execution}", flush=True)
        self.stage = "EXECUTION_" + phase.upper() + "_MONITOR"
        deadline = time.monotonic() + 300
        while True:
            execution_doc = self.get(JOB_ID + "/executions/" + execution + API)
            require(execution_doc.get("id", "").lower() == (JOB_RESOURCE + "/executions/" + execution).lower(),
                    "Execution readback scope mismatch")
            actual = execution_doc["properties"].get("template", {})
            expected = self.templates[phase]["resources"][0]["properties"]["template"]
            require(len(actual.get("containers", [])) == 1, "Execution container readback missing")
            # API 2024-03-01 execution DTO does not expose volumeMounts/volumes.
            # Verify them on the job before start and require actual CIFS runtime logs.
            for key in ("name", "image", "command", "args", "resources"):
                require(actual["containers"][0].get(key) == expected["containers"][0][key], "Execution frozen configuration mismatch")
            require(not actual["containers"][0].get("env") and not actual.get("initContainers"), "Unexpected execution environment")
            status = execution_doc["properties"]["status"]
            self.state["executions"][phase]["status"] = status
            self.save()
            if status == "Succeeded":
                break
            require(status not in ("Failed", "Stopped", "Canceled", "Degraded"), "Execution terminal failure; B blocked")
            require(time.monotonic() < deadline, "Monitoring deadline reached; durable status recorded, no automatic stop/retry")
            time.sleep(5)
        # Azure ingestion can lag; bounded read-only log queries, never rerun the activity for logs.
        deadline = time.monotonic() + 180
        self.stage = "EXECUTION_" + phase.upper() + "_LOGS"
        while True:
            try:
                ok = self.log_checks(self.query_logs(execution), phase)
            except RuntimeError as error:
                if str(error).startswith("Synthetic FAIL"):
                    raise
                ok = False
            if ok:
                break
            require(time.monotonic() < deadline, "Succeeded but safe logs NOT VERIFIED; stop before next phase")
            time.sleep(10)
        actual_history = self.executions()
        require({x["name"] for x in actual_history} == set(expected_previous) | {execution}, "Unexpected concurrent execution; stop")
        self.check_production()
        self.state["executions"][phase]["safeChecks"] = "PASS"
        self.save()
        print(f"{phase.upper()} PASS: Succeeded + CIFS + UID/GID/private modes + synthetic checks", flush=True)
        return execution

    def preflight(self):
        self.stage = "PREFLIGHT_SUBSCRIPTION"
        require(self.guard.az(["account", "show"])["id"] == SUB, "Wrong subscription")
        self.passed(self.stage)
        self.stage = "PREFLIGHT_PRODUCTION"
        self.check_production()
        self.passed(self.stage)
        self.stage = "PREFLIGHT_STORAGE"
        self.storage()
        self.passed(self.stage)
        self.stage = "PREFLIGHT_DEPLOYMENTS"
        self.no_deployments()
        self.passed(self.stage)
        self.stage = "PREFLIGHT_LOG_ANALYTICS_DISCOVERY"
        environment = object_value(self.get(ENV_ID + API))
        props = object_value(environment.get("properties"))
        logs = props.get("appLogsConfiguration")
        if logs is None:
            raise RunnerError("LOG_CONFIGURATION_MISSING")
        logs = object_value(logs)
        analytics = logs.get("logAnalyticsConfiguration")
        if analytics is None:
            raise RunnerError("LOG_WORKSPACE_NOT_CONFIGURED_OR_NOT_DIRECT")
        analytics = object_value(analytics)
        self.workspace = analytics.get("customerId")
        if not isinstance(self.workspace, str) or not re.fullmatch(r"[a-fA-F0-9-]{36}", self.workspace):
            raise RunnerError("LOG_WORKSPACE_ID_MISSING_OR_INVALID")
        self.stage = "PREFLIGHT_LOG_ANALYTICS_AUTHORIZATION"
        result = self.log_api("print Ready=1")
        if result.get("error") or self.query_rows(result, "Ready") != [1]:
            raise RunnerError("LOG_QUERY_PROBE_INVALID")
        self.stage = "PREFLIGHT_LOG_ANALYTICS_SCHEMA"
        self.log_schema = self.select_log_schema(self.log_api(metadata=True))
        self.passed("PREFLIGHT_LOG_ANALYTICS")
        self.stage = "PREFLIGHT_JOB_RECONCILIATION"
        job = self.get(JOB_ID + API, missing=["ResourceNotFound"])
        if job is not None:
            object_value(job)
            self.verify_job(job, "seed")
            require(not self.executions(), "Existing executions: --inspect only; seed must not be repeated")
        self.passed(self.stage)
        return job

    def main(self):
        self.stage = "RECEIPT_GATE"
        require(not RECEIPT.exists(), "Receipt exists: use --inspect; no automatic resume")
        job = self.preflight()
        self.stage = "RECEIPT_CREATE"
        # Exclusive creation also prevents two local runners racing after read-only preflight.
        fd = os.open(RECEIPT, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
        os.close(fd)
        self.save()
        print("PREFLIGHT PASS; ENVIRONMENT STORAGE VERIFIED; Production guard PASS", flush=True)
        if job is None:
            self.deploy("seed")
        a = self.run_execution("seed", [])
        self.deploy("verify")
        b = self.run_execution("verify", [a])
        require(a != b, "Execution IDs must differ")
        self.check_production()
        with urllib.request.urlopen(HEALTH, timeout=15) as response:
            require(response.status == 200, "Production health not 200")
        self.state["overall"] = "PASS"
        self.state["productionMetadata"] = "UNCHANGED"
        self.state["productionHealth"] = 200
        self.save()
        print("OVERALL PASS: Azure SMB persistence; both synthetic Unprotect; wrong purpose/application rejected")
        print("PRODUCTION UNCHANGED; health 200; no key transfer/database/Backend operation")

    def inspect(self):
        # Read-only: never clears receipt, changes a template or starts an execution.
        self.stage = "INSPECT_RECEIPT"
        print(json.dumps({"receiptExists": RECEIPT.exists()}))
        if RECEIPT.exists():
            receipt = object_value(json.loads(RECEIPT.read_text()))
            operations = receipt.get("operations")
            executions = receipt.get("executions")
            # Do not dump an untrusted receipt. Any existing receipt prevents a fresh run.
            print(json.dumps({"receiptOperationsCount": len(operations) if isinstance(operations, list) else None,
                              "receiptExecutionsCount": len(executions) if isinstance(executions, dict) else None,
                              "writeIntentRecorded": bool(operations)}))
        self.stage = "INSPECT_PRODUCTION"
        self.check_production()
        self.passed(self.stage)
        self.stage = "INSPECT_DEPLOYMENTS"
        absent = True
        for phase in ("seed", "verify"):
            name = "uninet-dp-synthetic-" + phase + "-20261127"
            deployment = self.get(BASE + "/providers/Microsoft.Resources/deployments/" + name + "?api-version=2022-09-01",
                                  missing=["DeploymentNotFound"])
            absent &= deployment is None
            status = "NOT_FOUND" if deployment is None else object_value(deployment.get("properties")).get("provisioningState")
            require(status in ("NOT_FOUND", "Succeeded", "Failed", "Canceled", "Running", "Accepted", "Creating", "Deleting"),
                    "Deployment status unrecognized")
            print(json.dumps({"deployment": name, "status": status}))
        self.no_deployments()
        self.passed(self.stage)
        self.stage = "INSPECT_JOB_EXECUTIONS"
        job = self.get(JOB_ID + API, missing=["ResourceNotFound"])
        if job is not None:
            history = self.executions()
            print(json.dumps({"job": "PRESENT", "executionCount": len(history)}))
        else:
            print("JOB NOT FOUND; EXECUTION RESOURCE UNAVAILABLE BECAUSE PARENT ABSENT")
        self.passed(self.stage)
        return not RECEIPT.exists() and absent and job is None

    def diagnose(self):
        clear = self.inspect()
        self.preflight()
        self.stage = "DIAGNOSTIC_COMPLETE"
        print(json.dumps({"readOnlyDiagnostic": "PASS", "freshRunGatesPass": clear,
                          "receiptExists": RECEIPT.exists(), "writeMayHaveBeenSubmitted": False}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--inspect", action="store_true", help="Read-only reconciliation; no resume or start")
    parser.add_argument("--diagnose", action="store_true", help="Read-only state reconciliation and staged preflight; never deploy/start")
    options = parser.parse_args()
    runner = None
    bootstrap_stage = "BOOTSTRAP_GUARD"
    try:
        guard = load_guard()
        bootstrap_stage = "BOOTSTRAP_TEMPLATE_FINGERPRINT"
        runner = Runner(guard, load_templates())
        if options.diagnose:
            runner.diagnose()
        elif options.inspect:
            runner.inspect()
        else:
            runner.main()
    except (Exception, KeyboardInterrupt) as error:
        print("STOP " + json.dumps(error_diagnostic(error, runner, bootstrap_stage)), flush=True)
        if runner is not None and runner.baseline is not None:
            try:
                runner.check_production()
                with urllib.request.urlopen(HEALTH, timeout=15) as response:
                    require(response.status == 200, "Health failed")
                print("FINAL PRODUCTION METADATA UNCHANGED; health 200")
            except Exception:
                print("FINAL PRODUCTION PRESERVATION NOT VERIFIED; no Production write attempted")
        raise SystemExit(1)
