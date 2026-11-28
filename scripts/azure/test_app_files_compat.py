"""Windows synthetic-only two-process and receipt tests; no Azure or Production inputs."""
import base64
import hashlib
import json
import os
import subprocess
import tempfile
import unittest
import uuid
from pathlib import Path
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec, utils
from cryptography.exceptions import InvalidSignature

DLL = 'D:/uninet/artifacts/dp-app-files-20261128/bin/DpAppFilesCompat.dll'


def canonical(x): return json.dumps(x, sort_keys=True, separators=(',', ':')).encode()


class AppProbeTests(unittest.TestCase):
    def test_guard_fixtures(self):
        p = subprocess.run(['dotnet', DLL, '--guard-self-test'], capture_output=True, timeout=30)
        self.assertEqual(p.returncode, 0)
        self.assertEqual(json.loads(p.stdout)['Status'], 'PASS')

    def test_two_processes_and_signed_receipt(self):
        with tempfile.TemporaryDirectory(prefix='uninet-app-fixture-') as temp:
            run = uuid.uuid4().hex
            root = Path(temp) / ('uninet-dp-app-' + run)
            image = 'docker.io/trangtanduoc/uninet-dp-rehearsal@sha256:' + '1' * 64
            keys = {p: ec.generate_private_key(ec.SECP256R1()) for p in ('seed', 'verify')}
            receipts = {}
            challenges = {p: os.urandom(32).hex() for p in keys}
            ids = {p: 'uninet-dp-files-compat--' + p + '-replica' for p in keys}
            for phase in keys:
                key = keys[phase]
                env = {**os.environ, 'SYNTHETIC_RUN_ID': run, 'SYNTHETIC_CHALLENGE': challenges[phase],
                       'SYNTHETIC_IMAGE': image, 'CONTAINER_APP_NAME': 'uninet-dp-files-compat',
                       'CONTAINER_APP_REVISION': 'uninet-dp-files-compat--' + phase, 'HOSTNAME': ids[phase],
                       'SYNTHETIC_SIGNING_KEY': base64.b64encode(key.private_bytes(serialization.Encoding.DER,
                         serialization.PrivateFormat.PKCS8, serialization.NoEncryption())).decode()}
                if phase == 'verify':
                    env.update(SYNTHETIC_SEED_EXECUTION=ids['seed'], SYNTHETIC_SEED_CHALLENGE=challenges['seed'],
                        SYNTHETIC_SEED_RECEIPT_DIGEST=hashlib.sha256(receipts['seed']).hexdigest(),
                        SYNTHETIC_SEED_PUBLIC_KEY=base64.b64encode(keys['seed'].public_key().public_bytes(
                            serialization.Encoding.DER, serialization.PublicFormat.SubjectPublicKeyInfo)).decode())
                args = ['dotnet', DLL, '--phase', phase, '--root', str(root), '--windows-fixture', 'true']
                p = subprocess.run(args, env=env, capture_output=True, timeout=30)
                self.assertEqual(p.returncode, 0, 'Probe failure; raw output withheld')
                self.assertEqual(json.loads(p.stdout)['Status'], 'PASS')
                data = (root / 'receipts' / (ids[phase] + '.json')).read_bytes()
                receipts[phase] = data
                receipt = json.loads(data); payload = receipt['payload']; sig = base64.b64decode(receipt['signature'])
                signature = utils.encode_dss_signature(int.from_bytes(sig[:32], 'big'), int.from_bytes(sig[32:], 'big'))
                key.public_key().verify(signature, canonical(payload), ec.ECDSA(hashes.SHA256()))
                self.assertEqual(payload['schemaVersion'], 2)
                self.assertEqual(payload['revisionId'], env['CONTAINER_APP_REVISION'])
                self.assertEqual(payload['executionId'], ids[phase])
                self.assertTrue(payload['checks']['assessorProfileUnprotect'])
                self.assertFalse(payload['checks']['cifs'])
                with self.assertRaises(InvalidSignature):
                    keys['verify' if phase == 'seed' else 'seed'].public_key().verify(signature, canonical(payload), ec.ECDSA(hashes.SHA256()))
                p = subprocess.run(args, env=env, capture_output=True, timeout=30)
                self.assertNotEqual(p.returncode, 0, 'Duplicate phase accepted')
            a, b = [json.loads(receipts[p])['payload'] for p in ('seed', 'verify')]
            self.assertEqual(a['artifactManifestDigest'], b['artifactManifestDigest'])
            self.assertNotEqual(a['processInstanceId'], b['processInstanceId'])
            self.assertNotEqual(a['revisionId'], b['revisionId'])


if __name__ == '__main__': unittest.main()
