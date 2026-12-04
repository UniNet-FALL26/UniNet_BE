"""Synthetic protocol model ONLY. No Azure/network, credentials or executable deployment path.

Models a live authenticated request/reply channel whose implementation is deliberately absent.
Windows must durably consume the single grant before Cloud Shell can submit anything.
"""
import hashlib
import hmac
import json
import os
import time
import uuid
from pathlib import Path

TARGET = '395259d2-88e2-44e1-8d0e-4d0c4973fde7/rg-uninet-student/uninet-backend-api'
CANDIDATE = 'uninet-gemini-apikey-20261127r1'


class Stop(RuntimeError):
    pass


def canonical(v):
    return json.dumps(v, sort_keys=True, separators=(',', ':')).encode()


def fingerprint(v):
    return hashlib.sha256(canonical(v)).hexdigest()


def append_event(directory, event):
    """Create-only file with fsync; Windows ACL/DPAPI integration is not modeled."""
    directory = Path(directory)
    path = directory / ('event-' + str(len(list(directory.glob('event-*.json')))).zfill(4) + '.json')
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    with os.fdopen(fd, 'wb') as f:
        f.write(canonical(event))
        f.flush()
        os.fsync(f.fileno())


class Coordinator:
    def __init__(self, directory, checkpoint, session, key, persist=append_event):
        self.directory = Path(directory)
        self.persist = persist
        self.key = key
        self.checkpoint = checkpoint  # SYNTHETIC digests only; real recovery state needs DPAPI.
        self.session = session
        self.operation = str(uuid.uuid4())
        self.directory.mkdir(mode=0o700)
        self.persist(self.directory, {'state': 'RECOVERY_CHECKPOINT_DURABLE', 'operation': self.operation,
                                     'session': session, 'checkpoint': checkpoint})

    def authorize_once(self, challenge, session, checkpoint):
        if session != self.session or checkpoint != self.checkpoint:
            raise Stop('SESSION_OR_CHECKPOINT_MISMATCH')
        # Atomic exclusive claim first: crash/failed journal after claim permanently blocks new grants.
        fd = os.open(self.directory / 'grant-consumed.lock', os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
        with os.fdopen(fd, 'wb') as f:
            f.write(b'UNCERTAIN_NO_REISSUE'); f.flush(); os.fsync(f.fileno())
        permit = {'operation': self.operation, 'session': session, 'challenge': challenge,
                  'checkpoint': checkpoint, 'target': TARGET, 'candidate': CANDIDATE,
                  'expires': int(time.time()) + 10}
        # This record means MAY_HAVE_SUBMITTED, even if executor never receives the response.
        self.persist(self.directory, {'state': 'MAY_HAVE_SUBMITTED_NO_REISSUE', 'permit': permit})
        signature = hmac.new(self.key, canonical(permit), hashlib.sha256).hexdigest()
        return permit, signature


def run_synthetic_executor(client, channel, key, session, operation, expected_checkpoint):
    """Channel must be live/authenticated; no offline permit files accepted in this model."""
    before = client.read()
    if before['candidateExists'] or before['concurrentMutation']:
        raise Stop('PREFLIGHT_REJECTED')
    if before['checkpoint'] != expected_checkpoint:
        raise Stop('CHECKPOINT_MISMATCH')
    challenge = str(uuid.uuid4())
    # Channel unavailable or reply lost => exception; never enter submit.
    permit, signature = channel.authorize_once(challenge, session, expected_checkpoint)
    expected = hmac.new(key, canonical(permit), hashlib.sha256).hexdigest()
    if not hmac.compare_digest(expected, signature):
        raise Stop('BAD_ACK_SIGNATURE')
    if not (permit['operation'] == operation and permit['session'] == session
            and permit['challenge'] == challenge and permit['checkpoint'] == expected_checkpoint
            and permit['target'] == TARGET and permit['candidate'] == CANDIDATE
            and time.time() <= permit['expires'] <= time.time() + 11):
        raise Stop('PERMIT_MISMATCH_OR_EXPIRED')
    if not channel.live():
        raise Stop('COORDINATION_UNAVAILABLE')
    if client.read() != before:
        raise Stop('IMMEDIATE_DRIFT')
    # No await/network coordination between final live check and single request dispatch in real adapter.
    if not channel.live():
        raise Stop('COORDINATION_UNAVAILABLE')
    client.submit_once()
    after = client.read()
    if not after['candidateMatches'] or after['oldProof'] != before['oldProof']:
        raise Stop('PRESERVATION_MISMATCH')
    return 'SYNTHETIC_PASS'


def reconcile_only(client, checkpoint):
    state = client.read()
    if state['oldProof'] != checkpoint['oldProof']:
        raise Stop('PRESERVATION_MISMATCH')
    return {'candidateExists': state['candidateExists'], 'candidateMatches': state['candidateMatches'],
            'replayPermitted': False, 'writes': 0}
