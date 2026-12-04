import copy
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import gemini_coordination_model as m


class Client:
    def __init__(self):
        self.state = dict(candidateExists=False, candidateMatches=False, concurrentMutation=False,
                          checkpoint='synthetic-checkpoint', oldProof='synthetic-hmac')
        self.writes = 0
        self.fault = None
    def read(self): return copy.deepcopy(self.state)
    def submit_once(self):
        self.writes += 1
        if self.fault == 'during': raise TimeoutError()
        self.state['candidateExists'] = self.state['candidateMatches'] = True
        if self.fault == 'after': raise TimeoutError()
        if self.fault == 'old': self.state['oldProof'] = 'mismatch'


class ProtocolTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup)
        self.c = m.Coordinator(Path(self.tmp.name) / 'op', 'synthetic-checkpoint', 'session-A', b'synthetic-auth-key')
        self.c.live = lambda: True
        self.client = Client()
    def run_executor(self):
        return m.run_synthetic_executor(self.client, self.c, self.c.key, 'session-A', self.c.operation, self.c.checkpoint)
    def test_normal(self):
        self.assertEqual(self.run_executor(), 'SYNTHETIC_PASS'); self.assertEqual(self.client.writes, 1)
    def test_session_loss_before_patch(self):
        self.c.live = lambda: False
        with self.assertRaises(m.Stop): self.run_executor()
        self.assertEqual(self.client.writes, 0)
        self.assertTrue((self.c.directory / 'grant-consumed.lock').exists())
    def test_during_patch_loss(self):
        self.client.fault = 'during'
        with self.assertRaises(TimeoutError): self.run_executor()
        self.assertEqual(self.client.writes, 1)
        self.assertFalse(m.reconcile_only(self.client, {'oldProof': 'synthetic-hmac'})['replayPermitted'])
    def test_after_patch_before_response(self):
        self.client.fault = 'after'
        with self.assertRaises(TimeoutError): self.run_executor()
        self.assertTrue(m.reconcile_only(self.client, {'oldProof': 'synthetic-hmac'})['candidateMatches'])
        self.assertEqual(self.client.writes, 1)
    def test_journal_write_failure(self):
        self.c.persist = lambda *args: (_ for _ in ()).throw(OSError())
        with self.assertRaises(OSError): self.run_executor()
        self.assertEqual(self.client.writes, 0)
        self.assertTrue((self.c.directory / 'grant-consumed.lock').exists())
    def test_recovery_state_unavailable(self):
        self.c.authorize_once = lambda *args: (_ for _ in ()).throw(FileNotFoundError())
        with self.assertRaises(FileNotFoundError): self.run_executor()
        self.assertEqual(self.client.writes, 0)
    def test_concurrent_mutation(self):
        original = self.c.authorize_once
        def grant(*args):
            result = original(*args); self.client.state['oldProof'] = 'changed'; return result
        self.c.authorize_once = grant
        with self.assertRaises(m.Stop): self.run_executor()
        self.assertEqual(self.client.writes, 0)
    def test_candidate_already_exists(self):
        self.client.state['candidateExists'] = True
        with self.assertRaises(m.Stop): self.run_executor()
        self.assertEqual(self.client.writes, 0)
    def test_old_secret_mismatch(self):
        self.client.fault = 'old'
        with self.assertRaises(m.Stop): self.run_executor()
        with self.assertRaises(m.Stop): m.reconcile_only(self.client, {'oldProof': 'synthetic-hmac'})
    def test_second_grant_and_other_session_rejected(self):
        self.run_executor()
        with self.assertRaises(FileExistsError): self.c.authorize_once('new', 'session-A', self.c.checkpoint)
        with self.assertRaises(m.Stop): self.c.authorize_once('new', 'session-B', self.c.checkpoint)
    def test_lost_ack(self):
        original = self.c.authorize_once
        def lost(*args): original(*args); raise ConnectionError()
        self.c.authorize_once = lost
        with self.assertRaises(ConnectionError): self.run_executor()
        self.assertEqual(self.client.writes, 0)
        self.assertTrue((self.c.directory / 'grant-consumed.lock').exists())
    def test_tampered_ack(self):
        original = self.c.authorize_once
        def tampered(*args):
            permit, signature = original(*args); permit['candidate'] = 'other'; return permit, signature
        self.c.authorize_once = tampered
        with self.assertRaises(m.Stop): self.run_executor()
        self.assertEqual(self.client.writes, 0)


if __name__ == '__main__': unittest.main()
