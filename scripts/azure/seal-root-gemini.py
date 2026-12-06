"""Windows only: reads root Gemini key in RAM; writes an encrypted envelope only."""
import argparse
import json
import os
from pathlib import Path

import gemini_secure_stage as s

ROOT = Path('D:/uninet/UniNet_BE')
OLD_JOURNAL = Path('D:/uninet/artifacts/production-integrations-20261127/staging-metadata/Cloudinary-20261127p1.intent.json')


def main():
    p = argparse.ArgumentParser()
    p.add_argument('--request', type=Path, required=True)
    p.add_argument('--expected-fingerprint', required=True)
    p.add_argument('--output', type=Path, required=True)
    args = p.parse_args()
    s.need(os.name == 'nt', 'WINDOWS_ROOT_SOURCE_REQUIRED')
    s.need(not args.output.resolve().is_relative_to(ROOT.resolve()), 'ENVELOPE_MUST_BE_OUTSIDE_REPOSITORY')
    s.need(args.request.stat().st_size <= 16384 and not args.request.is_symlink(), 'REQUEST_FILE_REJECTED')
    old_bytes = OLD_JOURNAL.read_bytes()
    s.need(json.loads(old_bytes)['state'] == 'STOP_RECONCILE_NO_REPLAY', 'CLOUDINARY_JOURNAL_CHANGED')
    lock = Path(os.environ['LOCALAPPDATA']) / 'UniNetAzureDeployments/new-secret-staging-20261127r1/Gemini/operation.lock'
    s.need(not lock.exists(), 'WINDOWS_GEMINI_INTENT_EXISTS')
    value = None
    # Match root source last occurrence, quotes and case-insensitive names; never fall back to E2E.
    for raw in (ROOT / '.env').read_text(encoding='utf-8-sig').splitlines():
        line = raw.strip()
        if line.startswith('export '):
            line = line[7:].lstrip()
        if not line or line.startswith('#') or '=' not in line:
            continue
        name, v = line.split('=', 1)
        if name.strip().casefold() == 'gemini__apikey':
            v = v.strip()
            if len(v) >= 2 and v[0] == v[-1] and v[0] in "\"'":
                v = v[1:-1]
            value = v
    s.need(value is not None and bool(value.strip()), 'BLOCKED_MISSING_ROOT_ENV_CREDENTIAL')
    request = json.loads(args.request.read_bytes())
    envelope = s.seal(request, args.expected_fingerprint, value)
    s.need(OLD_JOURNAL.read_bytes() == old_bytes and not lock.exists(), 'WINDOWS_JOURNAL_DRIFT')
    s.exclusive(args.output, s.canonical(envelope))
    print(json.dumps({'status': 'ROOT_GEMINI_ENCRYPTED_ONLY', 'operationId': request['operationId'],
                      'envelopeSha256': s.digest(s.canonical(envelope)), 'cloudinaryJournalUnchanged': True,
                      'windowsGeminiLockAbsent': True, 'plaintextFilesWritten': False, 'azureCalls': 0}))


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        print(json.dumps({'status': 'STOP', 'exceptionType': type(error).__name__,
                          'category': str(error) if isinstance(error, s.Stop) else 'LOCAL_INPUT_OR_CRYPTO_FAILURE', 'rawErrorWithheld': True}))
        raise SystemExit(1)
