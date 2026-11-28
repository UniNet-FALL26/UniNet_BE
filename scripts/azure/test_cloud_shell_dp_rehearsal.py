"""Offline risk-focused fixtures; no Azure, registry, database or keys used."""
import copy
import contextlib
import importlib.util
import io
import json
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

SPEC = importlib.util.spec_from_file_location("dp_runner", Path(__file__).with_name("cloud-shell-run-dp-rehearsal.py"))
m = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(m)
ROOT = Path(__file__).resolve().parents[2]


def templates():
    with patch.object(m, "HERE", ROOT / "docs" / "azure"):
        return m.load_templates()


def job(phase="seed"):
    value = copy.deepcopy(templates()[phase]["resources"][0])
    value["id"] = m.JOB_RESOURCE
    value["properties"]["provisioningState"] = "Succeeded"
    return value


def pass_logs(phase):
    return [json.dumps({"CifsMountVerified": True}), json.dumps({
        "Status": "PASS", "Phase": phase, "SyntheticOnly": True, "ReadWriteCreate": True,
        "PersistedPayloadVerified": phase == "verify", "LinuxUidGidAndModesVerified": True,
        "WindowsProcessFixture": False, "ProductionDataUsed": False, "KeyMaterialLogged": False})]


class SafetyTests(unittest.TestCase):
    def setUp(self):
        self.runner = m.Runner(Mock(), templates())
        self.runner.save = Mock()

    def test_reviewed_templates_and_actual_job(self):
        for phase in ("seed", "verify"):
            self.runner.verify_job(job(phase), phase)

    def test_template_change_rejected_before_azure(self):
        with tempfile.TemporaryDirectory() as folder:
            for phase in ("seed", "verify"):
                data = templates()[phase]
                data["resources"][0]["properties"]["template"]["containers"][0]["image"] = "bad:latest"
                Path(folder, f"DpRehearsal.{phase}.20261126.portal.arm.json").write_text(json.dumps(data))
            with patch.object(m, "HERE", Path(folder)), self.assertRaises(RuntimeError):
                m.load_templates()

    def test_wrong_scope_image_mount_credentials_or_policy_rejected(self):
        changes = [lambda v: v.update(id=m.JOB_RESOURCE.replace("rg-uninet-student", "other-rg")),
                   lambda v: v["properties"]["template"]["containers"][0].update(image="mutable:latest"),
                   lambda v: v["properties"]["template"]["volumes"][0].update(mountOptions="dir_mode=0777"),
                   lambda v: v["properties"]["configuration"].update(secrets=[{"name": "private"}]),
                   lambda v: v["properties"]["template"]["containers"][0].update(env=[{"name": "TOKEN", "value": "fixture"}]),
                   lambda v: v["properties"]["configuration"].update(replicaRetryLimit=1),
                   lambda v: v["properties"]["configuration"].update(triggerType="Schedule")]
        for change in changes:
            with self.subTest(change=change):
                value = job()
                change(value)
                with self.assertRaises(RuntimeError):
                    self.runner.verify_job(value, "seed")

    def test_safe_logs_require_both_markers_and_correct_phase(self):
        self.assertTrue(m.Runner.log_checks(pass_logs("seed"), "seed"))
        self.assertTrue(m.Runner.log_checks(pass_logs("verify"), "verify"))
        self.assertFalse(m.Runner.log_checks(pass_logs("seed"), "verify"))
        self.assertFalse(m.Runner.log_checks(pass_logs("verify")[1:], "verify"))
        self.assertFalse(m.Runner.log_checks(['{"Status":"PASS"}'], "seed"))
        with self.assertRaises(RuntimeError):
            m.Runner.log_checks(['{"Status":"FAIL"}'], "seed")

    def test_write_timeout_is_single_attempt_and_sanitized(self):
        with patch.object(m.subprocess, "run", side_effect=subprocess.TimeoutExpired("fixture", 1)) as call:
            with self.assertRaisesRegex(RuntimeError, "outcome uncertain"):
                self.runner.az(["rest", "--method", "post"], write=True)
            self.assertEqual(call.call_count, 1)

    def test_history_blocks_duplicate_start(self):
        self.runner.get = Mock(return_value=job())
        self.runner.executions = Mock(return_value=[{"name": "uninet-dp-rehearsal-old"}])
        self.runner.az = Mock()
        with self.assertRaisesRegex(RuntimeError, "Unexpected execution history"):
            self.runner.run_execution("seed", [])
        self.runner.az.assert_not_called()

    def test_start_id_is_tracked_before_terminal_failure(self):
        self.runner.get = Mock(side_effect=[job(), {"id": m.JOB_RESOURCE + "/executions/uninet-dp-rehearsal-one",
            "properties": {"status": "Failed", "template": {"containers": [job()["properties"]["template"]["containers"][0]]}}}])
        self.runner.executions = Mock(return_value=[])
        self.runner.check_production = Mock()
        self.runner.no_deployments = Mock()
        self.runner.az = Mock(return_value={"name": "uninet-dp-rehearsal-one", "id": m.JOB_RESOURCE + "/executions/uninet-dp-rehearsal-one"})
        with self.assertRaisesRegex(RuntimeError, "terminal failure"):
            self.runner.run_execution("seed", [])
        self.assertEqual(self.runner.state["executions"]["seed"]["status"], "Failed")
        self.assertEqual(self.runner.az.call_count, 1)

    def test_unknown_start_response_stops_without_second_start(self):
        self.runner.get = Mock(return_value=job())
        self.runner.executions = Mock(return_value=[])
        self.runner.check_production = Mock()
        self.runner.no_deployments = Mock()
        self.runner.az = Mock(return_value={})
        with self.assertRaisesRegex(RuntimeError, "Start response ID invalid"):
            self.runner.run_execution("seed", [])
        self.assertEqual(self.runner.az.call_count, 1)
        self.assertEqual(self.runner.state["operations"][-1]["outcome"], "INTENT_RECONCILE_IF_INTERRUPTED")

    def test_existing_receipt_blocks_rerun_before_preflight(self):
        with tempfile.TemporaryDirectory() as folder:
            receipt = Path(folder, "receipt.json")
            receipt.write_text("{}")
            self.runner.preflight = Mock()
            with patch.object(m, "RECEIPT", receipt), self.assertRaisesRegex(RuntimeError, "Receipt exists"):
                self.runner.main()
            self.runner.preflight.assert_not_called()

    def test_seed_failure_prevents_verify_deployment(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(m, "RECEIPT", Path(folder, "receipt.json")):
            self.runner.preflight = Mock(return_value=None)
            self.runner.deploy = Mock()
            self.runner.run_execution = Mock(side_effect=RuntimeError("Seed failed"))
            with self.assertRaises(RuntimeError):
                self.runner.main()
            self.runner.deploy.assert_called_once_with("seed")

    def test_happy_path_orders_seed_pass_before_verify(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(m, "RECEIPT", Path(folder, "receipt.json")):
            events = []
            self.runner.preflight = Mock(return_value=None)
            self.runner.deploy = lambda phase: events.append("deploy-" + phase)
            def run(phase, prior):
                events.append("pass-" + phase)
                self.assertEqual(prior, [] if phase == "seed" else ["A"])
                return "A" if phase == "seed" else "B"
            self.runner.run_execution = run
            self.runner.check_production = Mock()
            with patch.object(m.urllib.request, "urlopen") as health:
                health.return_value.__enter__.return_value.status = 200
                self.runner.main()
            self.assertEqual(events, ["deploy-seed", "pass-seed", "deploy-verify", "pass-verify"])
            self.assertEqual(self.runner.state["overall"], "PASS")

    def test_production_drift_and_pagination_fail_closed(self):
        self.runner.guard.production.side_effect = ["baseline", "changed"]
        self.runner.check_production()
        with self.assertRaisesRegex(RuntimeError, "Production metadata drift"):
            self.runner.check_production()
        self.runner.get = Mock(return_value={"value": [], "nextLink": m.JOB_ID + "/executions" + m.API})
        with self.assertRaisesRegex(RuntimeError, "pagination"):
            self.runner.listing(m.JOB_ID + "/executions" + m.API)


class PreflightDiagnosticTests(unittest.TestCase):
    def setUp(self):
        self.guard = Mock()
        self.guard.az.return_value = {"id": m.SUB}
        self.runner = m.Runner(self.guard, templates())
        self.runner.check_production = Mock()
        self.runner.storage = Mock()
        self.runner.no_deployments = Mock()
        self.environment = {"properties": {"appLogsConfiguration": {
            "destination": "log-analytics", "logAnalyticsConfiguration": {
                "customerId": "11111111-1111-1111-1111-111111111111"}}}}

    @staticmethod
    def metadata(modern=False):
        name = "ContainerAppConsoleLogs" if modern else "ContainerAppConsoleLogs_CL"
        fields = ["TimeGenerated", "JobName", "ContainerGroupName", "ContainerName", "Log"] if modern else [
            "TimeGenerated", "ContainerJobName_s", "ContainerGroupName_s", "ContainerName_s", "Log_s"]
        return {"tables": [{"name": name, "columns": [{"name": n} for n in fields]}]}

    def test_actual_null_analytics_shape_reproduces_original_bug(self):
        environment = {"properties": {"appLogsConfiguration": {"destination": None, "logAnalyticsConfiguration": None}}}
        with self.assertRaises(AttributeError):
            environment["properties"].get("appLogsConfiguration", {}).get("logAnalyticsConfiguration", {}).get("customerId")
        self.runner.get = Mock(return_value=environment)
        with self.assertRaises(m.RunnerError) as error:
            self.runner.preflight()
        diagnostic = m.error_diagnostic(error.exception, self.runner)
        self.assertEqual(diagnostic["stage"], "PREFLIGHT_LOG_ANALYTICS_DISCOVERY")
        self.assertEqual(diagnostic["category"], "LOG_WORKSPACE_NOT_CONFIGURED_OR_NOT_DIRECT")
        self.assertFalse(diagnostic["writeMayHaveBeenSubmitted"])

    def test_null_app_logs_and_malformed_properties_fail_closed(self):
        for value, category in [({"properties": {"appLogsConfiguration": None}}, "LOG_CONFIGURATION_MISSING"),
                                ({"properties": None}, "RESPONSE_SHAPE_INVALID")]:
            with self.subTest(category=category):
                self.runner.get = Mock(return_value=value)
                with self.assertRaises(m.RunnerError) as error:
                    self.runner.preflight()
                self.assertEqual(error.exception.category, category)

    def test_success_markers_include_all_preflight_stages(self):
        self.runner.get = Mock(side_effect=[self.environment, None])
        self.runner.log_api = Mock(side_effect=[{"tables": [{"columns": [{"name": "Ready"}], "rows": [[1]]}]}, self.metadata()])
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            self.assertIsNone(self.runner.preflight())
        for name in ("SUBSCRIPTION", "PRODUCTION", "STORAGE", "DEPLOYMENTS", "LOG_ANALYTICS", "JOB_RECONCILIATION"):
            self.assertIn("PREFLIGHT_" + name + "_PASS", out.getvalue())

    def test_probe_shape_invalid_and_partial_error_are_not_success(self):
        for response in ({"tables": None}, {"tables": [{"columns": [{"name": "Ready"}], "rows": [[0]]}]},
                         {"tables": [{"columns": [{"name": "Ready"}], "rows": [[1]]}], "error": {"message": "SECRET_FIXTURE"}}):
            with self.subTest(response=response):
                self.runner.get = Mock(return_value=self.environment)
                self.runner.log_api = Mock(return_value=response)
                with self.assertRaises((RuntimeError, TypeError)):
                    self.runner.preflight()
                self.assertEqual(self.runner.stage, "PREFLIGHT_LOG_ANALYTICS_AUTHORIZATION")

    def test_actual_metadata_selects_legacy_and_modern_schemas(self):
        for modern in (False, True):
            schema = self.runner.select_log_schema(self.metadata(modern))
            self.assertEqual(schema[0], "ContainerAppConsoleLogs" if modern else "ContainerAppConsoleLogs_CL")
        with self.assertRaisesRegex(m.RunnerError, "LOG_SCHEMA_NOT_AVAILABLE"):
            self.runner.select_log_schema({"tables": []})

    def test_query_groups_job_and_execution_filters_for_both_schemas(self):
        for modern in (False, True):
            self.runner.log_schema = self.runner.select_log_schema(self.metadata(modern))
            query = self.runner.build_log_query("uninet-dp-rehearsal-example")
            self.assertIn("== 'uninet-dp-rehearsal' AND (", query)
            self.assertIn(" OR ", query)
            self.assertIn("startswith 'uninet-dp-rehearsal-example-')", query)
            self.assertIn("== 'synthetic-dp'", query)
        with self.assertRaises(RuntimeError):
            self.runner.build_log_query("bad' OR true")

    def test_null_arm_page_and_invalid_rows_have_safe_categories(self):
        for doc in (None, {"value": None}, {"value": ["unexpected"]}):
            self.runner.get = Mock(return_value=doc)
            with self.assertRaises(m.RunnerError):
                self.runner.listing(m.JOB_ID + "/executions" + m.API)
        with self.assertRaisesRegex(m.RunnerError, "LOG_QUERY_ROW_SHAPE_INVALID"):
            self.runner.query_rows({"tables": [{"columns": [{"name": "Ready"}], "rows": [[]]}]}, "Ready")

    def test_error_output_never_contains_exception_message_or_payload(self):
        self.runner.stage = "PREFLIGHT_LOG_ANALYTICS_AUTHORIZATION"
        diagnostic = m.error_diagnostic(TypeError("SECRET_FIXTURE_TOKEN_RESPONSE"), self.runner)
        self.assertNotIn("SECRET_FIXTURE", json.dumps(diagnostic))
        self.assertEqual(set(diagnostic), {"stage", "exceptionType", "category", "writeMayHaveBeenSubmitted", "receiptExists"})

    def test_preflight_failure_does_not_create_receipt_or_write_intent(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(m, "RECEIPT", Path(folder, "receipt.json")):
            self.runner.preflight = Mock(side_effect=m.RunnerError("LOG_CONFIGURATION_MISSING"))
            self.runner.deploy = Mock()
            with self.assertRaises(m.RunnerError):
                self.runner.main()
            self.assertFalse(m.RECEIPT.exists())
            self.assertEqual(self.runner.state["operations"], [])
            self.runner.deploy.assert_not_called()

    def test_read_only_diagnose_cannot_deploy_or_create_receipt(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(m, "RECEIPT", Path(folder, "receipt.json")):
            self.runner.inspect = Mock(return_value=True)
            self.runner.preflight = Mock(return_value=None)
            self.runner.deploy = Mock()
            self.runner.diagnose()
            self.runner.deploy.assert_not_called()
            self.assertFalse(m.RECEIPT.exists())

    def test_uncertain_write_diagnostic_marks_submission_and_keeps_receipt(self):
        with tempfile.TemporaryDirectory() as folder, patch.object(m, "RECEIPT", Path(folder, "receipt.json")):
            self.runner.intent("start-seed")
            with patch.object(m.subprocess, "run", side_effect=subprocess.TimeoutExpired("fixture", 1)):
                with self.assertRaises(RuntimeError) as error:
                    self.runner.az(["rest", "--method", "post"], write=True)
            diagnostic = m.error_diagnostic(error.exception, self.runner)
            self.assertTrue(diagnostic["writeMayHaveBeenSubmitted"])
            self.assertTrue(diagnostic["receiptExists"])
            self.assertEqual(json.loads(m.RECEIPT.read_text())["operations"][0]["outcome"], "INTENT_RECONCILE_IF_INTERRUPTED")

    def test_json_null_query_response_rejected_without_raw_output(self):
        self.runner.workspace = "11111111-1111-1111-1111-111111111111"
        self.runner.az = Mock(return_value=None)
        with self.assertRaisesRegex(m.RunnerError, "RESPONSE_SHAPE_INVALID"):
            self.runner.log_api("print Ready=1")


if __name__ == "__main__":
    unittest.main()
