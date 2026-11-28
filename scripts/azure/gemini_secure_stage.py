"""Gemini-only transfer and one-attempt staging primitives. Import has no side effects."""
import base64
import copy
import hashlib
import hmac
import json
import os
import secrets
import stat
import time
import uuid
from pathlib import Path

from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import padding, rsa
from cryptography.hazmat.primitives.ciphers.aead import AESGCM

SUB = '395259d2-88e2-44e1-8d0e-4d0c4973fde7'
BASE = f'https://management.azure.com/subscriptions/{SUB}/resourceGroups/rg-uninet-student'
APP = BASE + '/providers/Microsoft.App/containerApps/uninet-backend-api'
API = '?api-version=2024-03-01'
NAME = 'uninet-gemini-apikey-20261127r1'
REV = 'uninet-backend-api--0000003'
OLD = {'neon-connection', 'jwt-signing-key', 'dockerio-trangtanduoc',
       'uninet-cloudinary-apikey-20261127p1', 'uninet-cloudinary-apisecret-20261127p1',
       'uninet-cloudinary-cloudname-20261127p1'}
DEST = {'schema': 1, 'subscription': SUB, 'resource': APP, 'secret': NAME, 'revision': REV,
        'sourceVariable': 'Gemini__ApiKey', 'algorithm': 'RSA-OAEP-SHA256+A256GCM'}


class Stop(RuntimeError):
    """Only constant category strings; never include remote content."""


def need(ok, category):
    if not ok:
        raise Stop(category)


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(',', ':'), ensure_ascii=True).encode()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def b64(data):
    return base64.b64encode(data).decode('ascii')


def unb64(text):
    return base64.b64decode(text, validate=True)


def exclusive(path, data):
    """Create-only, no symlink following; fsync file and parent on Linux."""
    fd = os.open(str(path), os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, 'O_NOFOLLOW', 0), 0o600)
    with os.fdopen(fd, 'wb') as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())
    if os.name == 'posix':
        fd = os.open(str(path.parent), os.O_RDONLY | os.O_DIRECTORY)
        try:
            os.fsync(fd)
        finally:
            os.close(fd)


def private_path(path, directory=False):
    info = path.lstat()
    need(not stat.S_ISLNK(info.st_mode), 'SYMLINK_REJECTED')
    need(stat.S_ISDIR(info.st_mode) if directory else stat.S_ISREG(info.st_mode), 'PATH_TYPE_REJECTED')
    if os.name == 'posix':
        need(info.st_uid == os.getuid() and stat.S_IMODE(info.st_mode) & 0o077 == 0, 'PRIVATE_MODE_REQUIRED')


def public_fingerprint(pem):
    key = serialization.load_pem_public_key(pem)
    need(isinstance(key, rsa.RSAPublicKey) and key.key_size == 3072, 'PUBLIC_KEY_TYPE_REJECTED')
    der = key.public_bytes(serialization.Encoding.DER, serialization.PublicFormat.SubjectPublicKeyInfo)
    return digest(der)


def validate_request(request, expiry=True):
    need(set(request) == set(DEST) | {'operationId', 'challenge', 'expiresAt', 'publicKeyPem', 'fingerprint'}, 'REQUEST_FIELDS_REJECTED')
    need(all(request[k] == v for k, v in DEST.items()), 'DESTINATION_MISMATCH')
    need(str(uuid.UUID(request['operationId'])) == request['operationId'], 'INVALID_OPERATION')
    need(len(unb64(request['challenge'])) == 32, 'INVALID_CHALLENGE')
    need(public_fingerprint(request['publicKeyPem'].encode()) == request['fingerprint'], 'FINGERPRINT_MISMATCH')
    if expiry:
        need(time.time() < request['expiresAt'] <= time.time() + 86460, 'REQUEST_EXPIRED_OR_INVALID')


def initialize(directory):
    # Caller checks all parent paths; fixed directory must not already exist.
    directory.mkdir(mode=0o700)
    private_path(directory, True)
    key = rsa.generate_private_key(public_exponent=65537, key_size=3072)
    pem = key.public_key().public_bytes(serialization.Encoding.PEM, serialization.PublicFormat.SubjectPublicKeyInfo)
    request = dict(DEST, operationId=str(uuid.uuid4()), challenge=b64(secrets.token_bytes(32)),
                   expiresAt=int(time.time()) + 86400, publicKeyPem=pem.decode(), fingerprint=public_fingerprint(pem))
    exclusive(directory / 'wrapping-key.pem', key.private_bytes(serialization.Encoding.PEM,
              serialization.PrivateFormat.PKCS8, serialization.NoEncryption()))
    exclusive(directory / 'preservation-hmac.key', secrets.token_bytes(32))
    exclusive(directory / 'transfer-request.json', canonical(request))
    return request


def seal(request, fingerprint, credential):
    validate_request(request)
    need(hmac.compare_digest(request['fingerprint'], fingerprint), 'OPERATOR_FINGERPRINT_MISMATCH')
    need(isinstance(credential, str) and 0 < len(credential.encode()) <= 8192, 'CREDENTIAL_SIZE_REJECTED')
    data_key, nonce = secrets.token_bytes(32), secrets.token_bytes(12)
    key = serialization.load_pem_public_key(request['publicKeyPem'].encode())
    wrapped = key.encrypt(data_key, padding.OAEP(mgf=padding.MGF1(hashes.SHA256()), algorithm=hashes.SHA256(), label=canonical(request)))
    ciphertext = AESGCM(data_key).encrypt(nonce, credential.encode(), canonical(request))
    return {'request': request, 'wrappedKey': b64(wrapped), 'nonce': b64(nonce), 'ciphertext': b64(ciphertext)}


def unwrap(directory, envelope, expected_hash, expiry=True):
    need(hmac.compare_digest(digest(canonical(envelope)), expected_hash), 'OPERATOR_ENVELOPE_HASH_MISMATCH')
    need(set(envelope) == {'request', 'wrappedKey', 'nonce', 'ciphertext'}, 'ENVELOPE_FIELDS_REJECTED')
    for name in ('transfer-request.json', 'wrapping-key.pem', 'preservation-hmac.key'):
        private_path(directory / name)
    request = json.loads((directory / 'transfer-request.json').read_bytes())
    validate_request(request, expiry)
    need(envelope['request'] == request, 'OPERATION_OR_DESTINATION_MISMATCH')
    key = serialization.load_pem_private_key((directory / 'wrapping-key.pem').read_bytes(), password=None)
    data_key = key.decrypt(unb64(envelope['wrappedKey']), padding.OAEP(mgf=padding.MGF1(hashes.SHA256()), algorithm=hashes.SHA256(), label=canonical(request)))
    nonce = unb64(envelope['nonce'])
    need(len(nonce) == 12, 'NONCE_SIZE_REJECTED')
    value = AESGCM(data_key).decrypt(nonce, unb64(envelope['ciphertext']), canonical(request)).decode()
    need(0 < len(value.encode()) <= 8192, 'CREDENTIAL_SIZE_REJECTED')
    return value


def secret_map(rows):
    need(isinstance(rows, list), 'SECRET_RESPONSE_REJECTED')
    need(all(isinstance(x, dict) and isinstance(x.get('name'), str) for x in rows), 'SECRET_RESPONSE_REJECTED')
    need(len({x['name'] for x in rows}) == len(rows), 'DUPLICATE_SECRET')
    # Preserve supported fields; fail rather than silently discard unknown semantics.
    need(all(set(x) <= {'name', 'value', 'identity', 'keyVaultUrl'} for x in rows), 'UNKNOWN_SECRET_FIELDS')
    return {x['name']: {k: x.get(k) for k in ('value', 'identity', 'keyVaultUrl')} for x in rows}


def proof(rows, key):
    return hmac.new(key, canonical(secret_map(rows)), hashlib.sha256).hexdigest()


def execute(directory, envelope, envelope_hash, client):
    """Client: guard(expected_names)->stable snapshot; secrets(); patch(body)."""
    private_path(directory, True)
    need(not (directory / 'operation.lock').exists(), 'EXISTING_OPERATION_INSPECT_ONLY')
    value = unwrap(directory, envelope, envelope_hash)
    # Lock before any live reads. Every failure after this requires inspection, not replay.
    exclusive(directory / 'operation.lock', canonical({'operationId': envelope['request']['operationId']}))
    stage, may_write = 'FRESH_PREFLIGHT', False
    sequence = 0

    def record(data):
        nonlocal sequence
        exclusive(directory / f'event-{sequence:03}.json', canonical(dict(data, time=int(time.time()))))
        sequence += 1

    try:
        record({'stage': stage, 'writeMayHaveBeenSubmitted': False})
        before = client.guard(OLD)
        old = client.secrets()
        need(set(secret_map(old)) == OLD, 'SIX_SECRET_NAMES_REQUIRED')
        need(all(isinstance(x.get('value'), str) and x['value'] and not x.get('keyVaultUrl') for x in old), 'EXISTING_VALUE_PRESERVATION_UNSUPPORTED')
        hkey = (directory / 'preservation-hmac.key').read_bytes()
        baseline = {'runtimeDigest': digest(canonical(before)), 'oldSecretsHmac': proof(old, hkey),
                    'envelopeHash': envelope_hash, 'operationId': envelope['request']['operationId']}
        exclusive(directory / 'baseline.json', canonical(baseline))
        stage = 'IMMEDIATE_RECHECK'
        need(client.guard(OLD) == before, 'PRODUCTION_DRIFT')
        need(secret_map(client.secrets()) == secret_map(old), 'EXISTING_SECRET_DRIFT')
        merged = copy.deepcopy(old) + [{'name': NAME, 'value': value}]
        stage = 'WRITE_INTENT'
        record({'stage': stage, 'patchLimit': 1, 'secretName': NAME, 'writeMayHaveBeenSubmitted': True})
        stage, may_write = 'PATCH_ONCE', True
        client.patch({'properties': {'configuration': {'secrets': merged}}})
        stage = 'POSTWRITE_VERIFY'
        record({'stage': stage, 'writeMayHaveBeenSubmitted': True})
        after = client.secrets()
        need(secret_map(after) == secret_map(merged), 'SECRET_PRESERVATION_OR_VALUE_MISMATCH')
        need(client.guard(OLD | {NAME}) == before, 'RUNTIME_DRIFT_AFTER_PATCH')
        result = {'status': 'PASS_STAGED_UNBOUND', 'patchSubmissionCount': 1, 'oldSecretsPreserved': True,
                  'geminiMatchesRootEnvelope': True, 'runtimeUnchanged': True, 'writeMayHaveBeenSubmitted': True}
        record(result)
        return result
    except BaseException as error:
        result = {'status': 'STOP_INSPECT_ONLY', 'stage': stage, 'exceptionType': type(error).__name__,
                  'category': str(error) if isinstance(error, Stop) else 'TRANSPORT_RESPONSE_OR_LOCAL_FAILURE',
                  'writeMayHaveBeenSubmitted': may_write, 'noRetry': True}
        try:
            record(result)
        except BaseException:
            pass
        return result


def inspect(directory, envelope, envelope_hash, client):
    """No local or Azure writes, even when prior intent exists."""
    private_path(directory, True)
    value = unwrap(directory, envelope, envelope_hash, expiry=False)
    private_path(directory / 'baseline.json')
    baseline = json.loads((directory / 'baseline.json').read_bytes())
    need(baseline['envelopeHash'] == envelope_hash, 'BASELINE_ENVELOPE_MISMATCH')
    rows = client.secrets()
    mapped = secret_map(rows)
    need(set(mapped) in (OLD, OLD | {NAME}), 'UNEXPECTED_SECRET_SET')
    old = [x for x in rows if x['name'] in OLD]
    need(hmac.compare_digest(proof(old, (directory / 'preservation-hmac.key').read_bytes()), baseline['oldSecretsHmac']), 'OLD_SECRET_PRESERVATION_FAILED')
    snapshot = client.guard(set(mapped))
    need(digest(canonical(snapshot)) == baseline['runtimeDigest'], 'RUNTIME_DRIFT')
    present = NAME in mapped
    need(not present or hmac.compare_digest(mapped[NAME]['value'], value), 'GEMINI_VALUE_MISMATCH')
    return {'status': 'READ_ONLY_RECONCILED', 'geminiPresent': present, 'geminiMatchesRootEnvelope': present,
            'sixPriorSecretsPreserved': True, 'runtimeUnchanged': True, 'azureWrites': 0, 'replayPermitted': False}
