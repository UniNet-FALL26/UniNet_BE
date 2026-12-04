"""Synthetic-only crypto, orchestration and actual HTTP adapter tests; never calls Azure."""
import copy
import importlib.util
import io
import json
import tempfile
import unittest
from types import SimpleNamespace
from pathlib import Path
from unittest.mock import patch

from cryptography.exceptions import InvalidTag
import gemini_secure_stage as s

spec = importlib.util.spec_from_file_location('transport', Path(__file__).with_name('cloud-shell-gemini-write.py'))
t = importlib.util.module_from_spec(spec)
spec.loader.exec_module(t)
VALUE = 'SYNTHETIC_GEMINI_VALUE_NOT_A_PROVIDER_KEY'


class Client:
    def __init__(self):
        self.rows = [{'name': n, 'value': 'SYNTHETIC_' + n} for n in sorted(s.OLD)]
        self.writes = 0
        self.fail = None
        self.directory = None

    def guard(self, names):
        s.need(set(s.secret_map(self.rows)) == names, 'NAMES')
        if self.fail == 'preflight':
            raise s.Stop('PRODUCTION_DRIFT')
        return {'revision': 'changed' if self.fail == 'drift' and self.writes else s.REV}

    def secrets(self):
        if self.fail == 'read':
            raise PermissionError('SYNTHETIC_SECRET_MUST_NOT_LOG')
        return copy.deepcopy(self.rows)

    def patch(self, body):
        intent = json.loads((self.directory / 'event-001.json').read_bytes())
        assert intent['stage'] == 'WRITE_INTENT'
        self.writes += 1
        self.rows = copy.deepcopy(body['properties']['configuration']['secrets'])
        if self.fail == 'uncertain':
            raise TimeoutError('SYNTHETIC_SECRET_MUST_NOT_LOG')
        if self.fail == 'interrupt':
            raise KeyboardInterrupt()
        if self.fail == 'old':
            self.rows[0]['value'] = 'SYNTHETIC_CHANGED'
        if self.fail == 'gemini':
            self.rows[-1]['value'] = 'SYNTHETIC_CHANGED'


class SecureTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory()
        cls.base = Path(cls.temp.name)
        cls.master = cls.base / 'master'
        cls.request = s.initialize(cls.master)
        cls.envelope = s.seal(cls.request, cls.request['fingerprint'], VALUE)
        cls.envhash = s.digest(s.canonical(cls.envelope))

    @classmethod
    def tearDownClass(cls):
        cls.temp.cleanup()

    def setUp(self):
        self.dir = self.base / self._testMethodName
        self.dir.mkdir(mode=0o700)
        for name in ('wrapping-key.pem', 'preservation-hmac.key', 'transfer-request.json'):
            s.exclusive(self.dir / name, (self.master / name).read_bytes())
        self.client = Client()
        self.client.directory = self.dir

    def execute(self):
        return s.execute(self.dir, self.envelope, self.envhash, self.client)

    def test_roundtrip(self):
        self.assertEqual(s.unwrap(self.dir, self.envelope, self.envhash), VALUE)
        self.assertNotIn(VALUE, json.dumps(self.envelope))

    def test_wrong_fingerprint(self):
        with self.assertRaises(s.Stop):
            s.seal(self.request, '0' * 64, VALUE)

    def test_wrong_hash(self):
        with self.assertRaises(s.Stop):
            s.unwrap(self.dir, self.envelope, '0' * 64)

    def test_destination_mismatch(self):
        req = dict(self.request, secret='different')
        with self.assertRaises(s.Stop):
            s.seal(req, req['fingerprint'], VALUE)

    def test_operation_mismatch(self):
        e = copy.deepcopy(self.envelope)
        e['request']['challenge'] = s.b64(b'a' * 32)
        with self.assertRaises(s.Stop):
            s.unwrap(self.dir, e, s.digest(s.canonical(e)))

    def test_tampered_ciphertext(self):
        e = copy.deepcopy(self.envelope)
        data = bytearray(s.unb64(e['ciphertext'])); data[0] ^= 1
        e['ciphertext'] = s.b64(bytes(data))
        with self.assertRaises(InvalidTag):
            s.unwrap(self.dir, e, s.digest(s.canonical(e)))

    def test_partial_envelope(self):
        e = dict(self.envelope); del e['nonce']
        with self.assertRaises(s.Stop):
            s.unwrap(self.dir, e, s.digest(s.canonical(e)))

    def test_expired(self):
        with patch.object(s.time, 'time', return_value=self.request['expiresAt'] + 1):
            with self.assertRaises(s.Stop):
                s.unwrap(self.dir, self.envelope, self.envhash)
            self.assertEqual(s.unwrap(self.dir, self.envelope, self.envhash, expiry=False), VALUE)

    def test_success_and_replay(self):
        r = self.execute()
        self.assertEqual(r['status'], 'PASS_STAGED_UNBOUND')
        self.assertEqual(self.client.writes, 1)
        with self.assertRaises(s.Stop):
            self.execute()
        self.assertEqual(self.client.writes, 1)

    def test_preflight_failure_no_write(self):
        self.client.fail = 'preflight'
        r = self.execute()
        self.assertFalse(r['writeMayHaveBeenSubmitted'])
        self.assertEqual(self.client.writes, 0)

    def test_read_permission_failure(self):
        self.client.fail = 'read'
        r = self.execute()
        self.assertEqual(self.client.writes, 0)
        self.assertNotIn('SYNTHETIC_SECRET', json.dumps(r))

    def test_uncertain_write_reconciles_without_replay(self):
        self.client.fail = 'uncertain'
        r = self.execute()
        self.assertTrue(r['writeMayHaveBeenSubmitted'])
        before = {p.name: p.read_bytes() for p in self.dir.iterdir()}
        result = s.inspect(self.dir, self.envelope, self.envhash, self.client)
        self.assertTrue(result['geminiMatchesRootEnvelope'])
        self.assertEqual(self.client.writes, 1)
        self.assertEqual(before, {p.name: p.read_bytes() for p in self.dir.iterdir()})

    def test_interruption(self):
        self.client.fail = 'interrupt'
        self.assertTrue(self.execute()['writeMayHaveBeenSubmitted'])
        self.assertEqual(self.client.writes, 1)

    def test_old_value_mutation(self):
        self.client.fail = 'old'
        self.assertEqual(self.execute()['status'], 'STOP_INSPECT_ONLY')
        with self.assertRaises(s.Stop):
            s.inspect(self.dir, self.envelope, self.envhash, self.client)

    def test_gemini_value_mutation(self):
        self.client.fail = 'gemini'
        self.assertEqual(self.execute()['status'], 'STOP_INSPECT_ONLY')

    def test_postwrite_production_drift(self):
        self.client.fail = 'drift'
        self.assertEqual(self.execute()['status'], 'STOP_INSPECT_ONLY')

    def test_journal_failure_blocks_write(self):
        original = s.exclusive
        def fail_intent(path, data):
            if path.name == 'event-001.json':
                raise OSError('Synthetic journal failure')
            original(path, data)
        with patch.object(s, 'exclusive', side_effect=fail_intent):
            self.assertFalse(self.execute()['writeMayHaveBeenSubmitted'])
        self.assertEqual(self.client.writes, 0)

    def test_receipts_have_no_plaintext(self):
        self.execute()
        for p in self.dir.glob('*.json'):
            self.assertNotIn(VALUE, p.read_text())
            for row in self.client.rows:
                self.assertNotIn(row['value'], p.read_text())

    def test_initialization_does_not_overwrite(self):
        with self.assertRaises(FileExistsError):
            s.initialize(self.dir)

    def test_duplicate_secret_rejected(self):
        with self.assertRaises(s.Stop):
            s.secret_map([{'name': 'a'}, {'name': 'a'}])

    def test_private_mode_and_symlink_guard(self):
        class FakePath:
            def __init__(self, mode): self.mode = mode
            def lstat(self): return SimpleNamespace(st_mode=self.mode, st_uid=123)
        with patch.object(s.os, 'name', 'posix'), patch.object(s.os, 'getuid', return_value=123, create=True):
            s.private_path(FakePath(0o100600))
            for mode in (0o100644, 0o120600):
                with self.assertRaises(s.Stop): s.private_path(FakePath(mode))


class TransportTests(unittest.TestCase):
    def arm(self, opener):
        a = object.__new__(t.Arm)
        a.token = 'SYNTHETIC_TOKEN'
        a.opener = opener
        a.patch_count = 0
        return a

    def body(self):
        return {'properties': {'configuration': {'secrets': [{'name': n, 'value': 'SYNTHETIC'} for n in s.OLD | {s.NAME}]}}}

    def test_actual_adapter_one_submission_on_timeout(self):
        class Opener:
            calls = 0
            def open(self, request, timeout):
                self.calls += 1
                assert request.get_method() == 'PATCH'
                assert request.full_url == s.APP + s.API
                raise TimeoutError('SYNTHETIC_SECRET')
        opener = Opener(); arm = self.arm(opener)
        with self.assertRaises(TimeoutError): arm.patch(self.body())
        with self.assertRaises(s.Stop): arm.patch(self.body())
        self.assertEqual(opener.calls, 1)

    def test_exact_target_and_payload(self):
        arm = self.arm(None)
        with self.assertRaises(s.Stop): arm.request('PATCH', 'https://example.invalid', self.body())
        with self.assertRaises(s.Stop): arm.patch({'properties': {'template': {}}})
        self.assertEqual(arm.patch_count, 0)

    def test_redirect_blocked(self):
        with self.assertRaises(s.Stop): t.NoRedirect().redirect_request(None)

    def test_real_guard_and_production_failures(self):
        env = [{'name': f, 'value': 'false'} for f in t.FLAGS]
        env += [{'name': 'ConnectionStrings__UniNet', 'secretRef': 'neon-connection'},
                {'name': 'Jwt__Key', 'secretRef': 'jwt-signing-key'}]
        app = {'id': s.APP.removeprefix('https://management.azure.com'), 'properties': {
            'provisioningState': 'Succeeded', 'latestRevisionName': s.REV, 'latestReadyRevisionName': s.REV,
            'template': {'containers': [{'name': 'uninet-backend-api', 'env': env}]},
            'configuration': {'secrets': [{'name': n} for n in s.OLD]}}}
        revs = {'value': [{'name': s.REV, 'properties': {'active': True, 'healthState': 'Healthy', 'template': {}}}]}
        replicas = {'value': [{'name': 'replica', 'properties': {'containers': [
            {'name': 'uninet-backend-api', 'ready': True, 'started': True, 'restartCount': 0}]}}]}
        deployments = {'value': []}
        class Health:
            status = 200
            def __enter__(self): return self
            def __exit__(self, *args): pass
        class Opener:
            def open(self, *args, **kwargs): return Health()
        for scenario in ('valid', 'worker', 'revision', 'secret', 'volume', 'restart', 'competing', 'pagination', 'reference'):
            with self.subTest(scenario=scenario):
                a, r, rp, d = copy.deepcopy((app, revs, replicas, deployments))
                if scenario == 'worker': a['properties']['template']['containers'][0]['env'][0]['value'] = 'true'
                if scenario == 'revision': a['properties']['latestRevisionName'] = 'different'
                if scenario == 'secret': a['properties']['configuration']['secrets'].append({'name': s.NAME})
                if scenario == 'volume': a['properties']['template']['volumes'] = [{'name': 'new'}]
                if scenario == 'restart': rp['value'][0]['properties']['containers'][0]['restartCount'] = 1
                if scenario == 'competing': d['value'] = [{'properties': {'provisioningState': 'Running'}}]
                if scenario == 'pagination': d['nextLink'] = 'more'
                if scenario == 'reference': r['value'][0]['properties']['template'] = {'secretRef': s.NAME}
                arm = self.arm(Opener())
                arm.get = lambda url: d if 'deployments?' in url else rp if '/replicas?' in url else r if '/revisions?' in url else a
                if scenario == 'valid':
                    self.assertEqual(arm.guard(s.OLD)['revision'], s.REV)
                else:
                    with self.assertRaises(s.Stop): arm.guard(s.OLD)
                self.assertEqual(arm.patch_count, 0)


if __name__ == '__main__':
    unittest.main()
