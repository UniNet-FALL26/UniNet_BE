"""Offline contract/security fixtures. Windows process tests never claim Azure CIFS PASS."""
import base64
import contextlib
import copy
import hashlib
import importlib.util
import io
import json
import os
import shutil
import subprocess
import tempfile
import unittest
import uuid
from pathlib import Path
from unittest.mock import Mock, patch
from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric import ec, utils
import signed_dp_receipts as r
from signed_dp_transport import Arm, ReceiptFiles, TransportError


def module(filename, name):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(filename))
    value = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(value)
    return value


c = module("cloud-shell-signed-dp-rehearsal.py", "signed_controller")
generator = module("prepare-signed-dp-bundle.py", "signed_templates")
IMAGE = "docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:" + "1" * 64


class SignedContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.dll = Path(os.environ.get("SIGNED_DP_TEST_DLL", "D:/uninet/artifacts/dp-signed-local-20261127/bin/DpSignedRehearsal/release/DpSignedRehearsal.dll"))
        if not cls.dll.exists() or os.name != "nt":
            raise unittest.SkipTest("Separate Windows process fixture requires built tool; Linux runtime tested separately")
        cls.temp = tempfile.TemporaryDirectory(prefix="uninet-signed-fixture-")
        cls.run_id = uuid.uuid4().hex
        cls.root = Path(cls.temp.name) / ("uninet-dp-signed-" + cls.run_id)
        cls.keys = {phase: r.new_key() for phase in ("seed", "verify")}
        cls.challenges = {phase: os.urandom(32).hex() for phase in cls.keys}
        cls.ids = {phase: "uninet-dp-rehearsal-fixture-" + phase for phase in cls.keys}
        cls.payloads, cls.bytes = {}, {}
        cls.call_tool("seed", cls.root, success=True)
        cls.bytes["seed"] = (cls.root / "receipts" / (cls.ids["seed"] + ".json")).read_bytes()
        cls.after_seed = Path(cls.temp.name) / "after-seed"
        shutil.copytree(cls.root, cls.after_seed)
        cls.call_tool("verify", cls.root, success=True)
        cls.bytes["verify"] = (cls.root / "receipts" / (cls.ids["verify"] + ".json")).read_bytes()
        for phase in cls.keys:
            cls.payloads[phase] = r.verify(cls.bytes[phase], cls.keys[phase][1], cls.expected(phase), allow_fixture=True)[0]

    @classmethod
    def tearDownClass(cls):
        cls.temp.cleanup()

    @classmethod
    def expected(cls, phase):
        return dict(runId=cls.run_id, phase=phase, challenge=cls.challenges[phase], executionId=cls.ids[phase], imageDigest=IMAGE,
                    seedReceiptDigest="" if phase == "seed" else hashlib.sha256(cls.bytes["seed"]).hexdigest())

    @classmethod
    def call_tool(cls, phase, root, success, overrides=None):
        env = {**os.environ, "SYNTHETIC_RUN_ID": cls.run_id, "SYNTHETIC_CHALLENGE": cls.challenges[phase], "SYNTHETIC_IMAGE": IMAGE,
               "CONTAINER_APP_JOB_EXECUTION_NAME": cls.ids[phase], "CONTAINER_APP_JOB_NAME": "uninet-dp-rehearsal",
               "SYNTHETIC_SIGNING_KEY": r.private_value(cls.keys[phase][0])}
        if phase == "verify":
            env.update(SYNTHETIC_SEED_EXECUTION=cls.ids["seed"], SYNTHETIC_SEED_CHALLENGE=cls.challenges["seed"],
                       SYNTHETIC_SEED_PUBLIC_KEY=cls.keys["seed"][1], SYNTHETIC_SEED_RECEIPT_DIGEST=hashlib.sha256(cls.bytes["seed"]).hexdigest())
        env.update(overrides or {})
        output = subprocess.run(["dotnet", str(cls.dll), "--phase", phase, "--root", str(root), "--windows-fixture", "true"],
                                capture_output=True, text=True, env=env, timeout=20)
        if (output.returncode == 0) != success:
            raise AssertionError("Synthetic fixture process had unexpected exit; output withheld")
        return output

    def check(self, phase="seed", data=None, expected=None, public=None, seen=None):
        return r.verify(data or self.bytes[phase], public or self.keys[phase][1], expected or self.expected(phase), seen, allow_fixture=True)

    def test_cross_language_signature_and_two_process_persistence(self):
        for phase in ("seed", "verify"):
            self.check(phase)
        self.assertEqual(self.payloads["seed"]["artifactManifestDigest"], self.payloads["verify"]["artifactManifestDigest"])
        self.assertNotEqual(self.payloads["seed"]["processInstanceId"], self.payloads["verify"]["processInstanceId"])

    def test_fixture_receipt_is_never_accepted_as_azure(self):
        with self.assertRaises(r.ReceiptError):
            r.verify(self.bytes["seed"], self.keys["seed"][1], self.expected("seed"))

    def test_invalid_signature(self):
        obj = r.parse(self.bytes["seed"])
        sig = bytearray(base64.b64decode(obj["signature"]))
        sig[0] ^= 1
        obj["signature"] = base64.b64encode(sig).decode()
        with self.assertRaisesRegex(r.ReceiptError, "SIGNATURE_INVALID"):
            self.check(data=r.canonical(obj))

    def test_wrong_phase_key(self):
        with self.assertRaisesRegex(r.ReceiptError, "SIGNATURE_INVALID"):
            self.check(public=self.keys["verify"][1])

    def test_wrong_challenge(self):
        expected = self.expected("seed")
        expected["challenge"] = "0" * 64
        with self.assertRaises(r.ReceiptError):
            self.check(expected=expected)

    def test_wrong_execution(self):
        expected = self.expected("seed")
        expected["executionId"] = "uninet-dp-rehearsal-other"
        with self.assertRaises(r.ReceiptError):
            self.check(expected=expected)

    def test_wrong_image(self):
        expected = self.expected("seed")
        expected["imageDigest"] = IMAGE.replace("1", "2")
        with self.assertRaises(r.ReceiptError):
            self.check(expected=expected)

    def test_stale_run(self):
        expected = self.expected("seed")
        expected["runId"] = uuid.uuid4().hex
        with self.assertRaises(r.ReceiptError):
            self.check(expected=expected)

    def test_duplicate_receipt(self):
        seen = set()
        self.check(seen=seen)
        with self.assertRaisesRegex(r.ReceiptError, "DUPLICATE_RECEIPT"):
            self.check(seen=seen)

    def test_partial_unsigned_and_duplicated_json(self):
        for data in (self.bytes["seed"][:20], b"{}", b'{"algorithm":"x","algorithm":"x"}'):
            with self.subTest(dataLength=len(data)), self.assertRaises(r.ReceiptError):
                self.check(data=data)

    def test_self_declared_public_key_and_non_boolean_checks_rejected(self):
        obj = r.parse(self.bytes["seed"])
        obj["publicKey"] = self.keys["seed"][1]
        with self.assertRaises(r.ReceiptError):
            self.check(data=r.canonical(obj))
        obj = r.parse(self.bytes["seed"])
        obj["payload"]["checks"]["keyMembership"] = 1
        with self.assertRaises(r.ReceiptError):
            self.check(data=r.canonical(obj))

    def test_missing_receipt(self):
        with self.assertRaises(r.ReceiptError):
            r.verify(b"", self.keys["seed"][1], self.expected("seed"), allow_fixture=True)

    def test_cross_phase_substitution(self):
        with self.assertRaises(r.ReceiptError):
            self.check("verify", data=self.bytes["seed"])

    def test_no_private_key_or_protected_payload_in_receipt(self):
        raw = self.bytes["seed"]
        self.assertNotIn(r.private_value(self.keys["seed"][0]).encode(), raw)
        self.assertNotIn(b"<key", raw)
        self.assertNotIn(b"GitHubPayload", raw)
        self.assertEqual(set(r.parse(raw)), {"algorithm", "payload", "signature"})

    def test_runtime_failure_and_negative_type_guards(self):
        out = subprocess.run(["dotnet", str(self.dll), "--guard-self-test"], capture_output=True, text=True, timeout=20)
        self.assertEqual(out.returncode, 0)
        self.assertFalse(json.loads(out.stdout)["AzureRuntimeVerified"])

    def test_modified_manifest_rejected_by_verify_process(self):
        with tempfile.TemporaryDirectory(prefix="uninet-signed-tamper-") as temp:
            root = Path(temp) / ("uninet-dp-signed-" + self.run_id)
            shutil.copytree(self.after_seed, root)
            state = root / "synthetic-state.json"
            state.write_bytes(state.read_bytes() + b" ")
            self.call_tool("verify", root, success=False)
            self.assertFalse((root / "receipts" / (self.ids["verify"] + ".json")).exists())

    def test_repeated_seed_or_verify_cannot_overwrite_receipts(self):
        original = self.bytes["seed"]
        self.call_tool("seed", self.root, success=False)
        self.call_tool("verify", self.root, success=False)
        self.assertEqual((self.root / "receipts" / (self.ids["seed"] + ".json")).read_bytes(), original)

    def test_wrong_seed_public_key_blocks_verify_before_receipt(self):
        with tempfile.TemporaryDirectory(prefix="uninet-signed-wrongkey-") as temp:
            root = Path(temp) / ("uninet-dp-signed-" + self.run_id)
            shutil.copytree(self.after_seed, root)
            self.call_tool("verify", root, success=False, overrides={"SYNTHETIC_SEED_PUBLIC_KEY": self.keys["verify"][1]})
            self.assertFalse((root / "receipts" / (self.ids["verify"] + ".json")).exists())

    def test_path_escape_and_wrong_builtin_identity_fail(self):
        with tempfile.TemporaryDirectory(prefix="uninet-signed-path-") as temp:
            self.call_tool("seed", Path(temp) / "wrong-root", success=False)
            self.call_tool("seed", Path(temp) / ("uninet-dp-signed-" + self.run_id), success=False,
                           overrides={"CONTAINER_APP_JOB_NAME": "other-job"})

    def test_modified_key_membership_rejected(self):
        with tempfile.TemporaryDirectory(prefix="uninet-signed-membership-") as temp:
            root = Path(temp) / ("uninet-dp-signed-" + self.run_id)
            shutil.copytree(self.after_seed, root)
            (root / "keys" / "unexpected.txt").write_text("fixture")
            self.call_tool("verify", root, success=False)

    def test_windows_junction_path_is_rejected(self):
        with tempfile.TemporaryDirectory(prefix="uninet-signed-junction-") as temp:
            root = Path(temp) / ("uninet-dp-signed-" + self.run_id)
            shutil.copytree(self.after_seed, root)
            keys = root / "keys"
            target = Path(temp) / "fixture-keys"
            keys.rename(target)
            # Both paths were just created under this disposable fixture, never production.
            command = "New-Item -ItemType Junction -Path '" + str(keys).replace("'", "''") + "' -Target '" + str(target).replace("'", "''") + "' | Out-Null"
            result = subprocess.run(["pwsh", "-NoProfile", "-NonInteractive", "-Command", command], capture_output=True, text=True, timeout=20)
            self.assertEqual(result.returncode, 0, "Fixture junction creation failed")
            self.call_tool("verify", root, success=False)
            self.assertFalse((root / "receipts" / (self.ids["verify"] + ".json")).exists())


class ControllerSafetyTests(unittest.TestCase):
    def make_controller(self):
        obj = object.__new__(c.Controller)
        obj.manifest = {"image": IMAGE}
        obj.templates = generator.make(IMAGE)
        obj.arm = Mock()
        obj.baseline = None
        obj.production = Mock()
        obj.no_competing = Mock()
        obj.stage, obj.may_write = "TEST", False
        obj.state = {"schemaVersion": 1, "runId": uuid.uuid4().hex, "image": IMAGE, "operations": [],
                     "phases": {phase: {"challenge": os.urandom(32).hex(), "publicKey": r.new_key()[1]} for phase in ("seed", "verify")}}
        obj.seen = set()
        obj.save = Mock()
        return obj

    def test_templates_no_secret_values_and_exact_resources(self):
        for phase, template in generator.make(IMAGE).items():
            self.assertEqual(len(template["resources"]), 1)
            config = template["resources"][0]["properties"]["configuration"]
            self.assertNotIn("secrets", config)
            env = template["resources"][0]["properties"]["template"]["containers"][0]["env"]
            signing = next(e for e in env if e["name"] == "SYNTHETIC_SIGNING_KEY")
            self.assertEqual(signing, {"name": "SYNTHETIC_SIGNING_KEY", "secretRef": "receipt-signing-" + phase})

    def test_private_signing_value_only_https_payload_not_cli_or_files(self):
        obj = self.make_controller()
        private, _ = r.new_key()
        obj.mutation = Mock(return_value={})
        obj.arm.call.side_effect = [None, {"properties": {"provisioningState": "Succeeded"}}]
        obj.verify_job = Mock()
        with patch.object(c, "JOURNAL", Path("does-not-exist")):
            obj.configure("seed", private)
        body = obj.mutation.call_args.args[3]
        self.assertEqual(body["properties"]["configuration"]["secrets"][0]["value"], r.private_value(private))

    def test_intent_precedes_uncertain_write_and_no_retry(self):
        obj = self.make_controller()
        events = []
        obj.save.side_effect = lambda: events.append("intent-saved")
        obj.arm.call.side_effect = TransportError("TRANSPORT_UNCERTAIN")
        with self.assertRaises(TransportError):
            obj.mutation("START_SEED", "POST", c.JOB + "/start" + c.API)
        self.assertEqual(events, ["intent-saved"])
        self.assertTrue(obj.may_write)
        self.assertEqual(obj.arm.call.call_count, 1)

    def test_production_drift_blocks_before_intent(self):
        obj = self.make_controller()
        obj.production.side_effect = RuntimeError("DRIFT")
        with self.assertRaises(RuntimeError):
            obj.mutation("CONFIGURE_SEED", "PUT", c.JOB + c.API, {})
        obj.arm.call.assert_not_called()
        self.assertEqual(obj.state["operations"], [])

    def test_existing_journal_blocks_even_if_empty(self):
        obj = self.make_controller()
        with tempfile.TemporaryDirectory() as temp:
            p = Path(temp) / "journal.json"
            p.touch()
            with patch.object(c, "JOURNAL", p), self.assertRaises(RuntimeError):
                obj.execute()
        obj.arm.call.assert_not_called()

    def test_unexpected_concurrent_execution_blocks_start(self):
        obj = self.make_controller()
        obj.verify_job = Mock()
        obj.history = Mock(return_value=[{"name": "uninet-dp-rehearsal-other", "properties": {"status": "Running"}}])
        obj.mutation = Mock()
        with self.assertRaises(RuntimeError):
            obj.start("seed", [])
        obj.mutation.assert_not_called()

    def test_concurrent_execution_blocks_verify_configuration(self):
        obj = self.make_controller()
        obj.state["phases"]["seed"].update(verified=True, status="Succeeded", executionId="uninet-dp-rehearsal-a")
        obj.verify_job = Mock()
        obj.history = Mock(return_value=[{"name": "uninet-dp-rehearsal-a", "properties": {"status": "Succeeded"}},
                                        {"name": "uninet-dp-rehearsal-other", "properties": {"status": "Running"}}])
        obj.mutation = Mock()
        with self.assertRaises(RuntimeError):
            obj.configure("verify", r.new_key()[0])
        obj.mutation.assert_not_called()

    def test_inspect_rejects_changed_receipt_bytes_without_mutation(self):
        obj = self.make_controller()
        obj.preflight = Mock()
        obj.history = Mock(return_value=[])
        obj.files = Mock()
        obj.files.read.return_value = b"fixture"
        obj.state["phases"]["seed"].update(executionId="uninet-dp-rehearsal-a", receiptDigest="old-hash")
        with tempfile.TemporaryDirectory() as temp:
            journal = Path(temp) / "journal.json"
            journal.write_text(json.dumps(obj.state))
            with patch.object(c, "JOURNAL", journal), patch.object(c.receipts, "verify", return_value=({}, "changed-hash")):
                with self.assertRaisesRegex(RuntimeError, "INSPECT_RECEIPT_BYTES_CHANGED"):
                    obj.inspect(True)
            self.assertEqual(json.loads(journal.read_text()), obj.state)
        self.assertTrue(all(call.args[0] == "GET" for call in obj.arm.call.call_args_list))

    def test_arm_cannot_write_production_or_other_scope(self):
        arm = Arm(c.SUB, c.BASE, c.JOB, c.ACCOUNT)
        with self.assertRaises(TransportError):
            arm.call("PUT", c.BASE + "/providers/Microsoft.App/containerApps/uninet-backend-api" + c.API, {})
        with self.assertRaises(TransportError):
            arm.call("GET", "/subscriptions/other/resourceGroups/other/x")

    def test_receipt_reader_cannot_read_key_xml_or_state(self):
        reader = ReceiptFiles(base64.b64encode(b"x" * 64).decode())
        for path in ("keys/key-x.xml", "rehearsal/" + "a" * 32 + "/synthetic-state.json", "../private"):
            with self.assertRaises(TransportError):
                reader.get(path)

    def test_read_access_failure_is_not_verified(self):
        reader = ReceiptFiles(base64.b64encode(b"x" * 64).decode())
        with patch("signed_dp_transport.request", side_effect=TransportError("HTTP_REJECTED_403")):
            with self.assertRaises(TransportError):
                reader.capability()

    def test_arm_requires_explicit_resource_not_found_code(self):
        arm = Arm(c.SUB, c.BASE, c.JOB, c.ACCOUNT)
        arm.token = "fixture-only"
        for body in (b"", b'{"error":{"code":"ResourceGroupNotFound"}}'):
            with patch("signed_dp_transport.request", return_value=(404, body)), self.assertRaises(TransportError):
                arm.call("GET", c.JOB + c.API, missing=True)
        with patch("signed_dp_transport.request", return_value=(404, b'{"error":{"code":"ResourceNotFound"}}')):
            self.assertIsNone(arm.call("GET", c.JOB + c.API, missing=True))

    def test_actual_job_policy_and_secret_reference_readback(self):
        obj = self.make_controller()
        actual = obj.payload("seed")
        actual["id"] = c.JOB
        actual["properties"]["provisioningState"] = "Succeeded"
        actual["properties"]["configuration"]["secrets"] = [{"name": "receipt-signing-seed"}]
        obj.verify_job(actual, "seed")
        actual["properties"]["template"]["containers"][0]["env"].append({"name": "TOKEN", "value": "fixture"})
        with self.assertRaises(RuntimeError):
            obj.verify_job(actual, "seed")

    def test_legacy_receipt_not_deleted_or_bypassed(self):
        obj = self.make_controller()
        with tempfile.TemporaryDirectory() as temp:
            Path(temp, "uninet-dp-rehearsal.receipt.json").write_text("{}")
            with patch.object(c, "HERE", Path(temp)), patch.object(c, "JOURNAL", Path(temp) / "new.json"), self.assertRaises(RuntimeError):
                obj.execute()
            self.assertTrue(Path(temp, "uninet-dp-rehearsal.receipt.json").exists())

    def test_signed_request_contains_no_credentials_in_url(self):
        reader = ReceiptFiles(base64.b64encode(b"x" * 64).decode())
        with patch("signed_dp_transport.request", return_value=(200, b"")) as request:
            reader.capability()
        args = request.call_args.args
        self.assertTrue(args[1].endswith("github-keyring?restype=share"))
        self.assertNotIn("SharedKey", args[1])
        self.assertIn("Authorization", args[2])

    def test_no_automatic_verification_after_seed_failure(self):
        obj = self.make_controller()
        obj.preflight = Mock()
        obj.files = Mock()
        obj.configure = Mock()
        obj.start = Mock(side_effect=RuntimeError("SEED_FAIL"))
        obj.arm.call.return_value = None
        with tempfile.TemporaryDirectory() as temp, patch.object(c, "JOURNAL", Path(temp) / "journal.json"):
            with self.assertRaises(RuntimeError):
                obj.execute()
        self.assertEqual(obj.configure.call_count, 1)
        self.assertEqual(obj.configure.call_args.args[0], "seed")


if __name__ == "__main__":
    unittest.main()
