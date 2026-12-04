"""Read-only rejected Job PUT reconciliation. Never creates, updates, starts, or resumes a job."""
import argparse
import hashlib
import importlib.util
import json
import re
import urllib.request
from pathlib import Path

from signed_dp_transport import TransportError, safe_azure_error

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('signed_readonly_controller', HERE / 'cloud-shell-signed-dp-rehearsal.py')
c = importlib.util.module_from_spec(spec)
spec.loader.exec_module(c)


class ReadOnlyArm:
    """Defense in depth: even an accidental controller mutation cannot reach ARM here."""
    def __init__(self, arm):
        self.arm = arm

    def call(self, method, path, payload=None, missing=False):
        credential_read = method == 'POST' and path == c.ACCOUNT + '/listKeys?api-version=2023-05-01' and payload is None
        if method != 'GET' and not credential_read:
            raise TransportError('RECONCILIATION_WRITE_FORBIDDEN')
        return self.arm.call(method, path, payload, missing=missing)


def safe_event(row):
    """Only the exact job's write/start/delete evidence, never request bodies or messages."""
    if row.get('resourceId', '').lower() != c.JOB.lower():
        return None
    operation = row.get('operationName', {}).get('value', '').lower()
    allowed = {'microsoft.app/jobs/write': 'Microsoft.App/jobs/write',
               'microsoft.app/jobs/start/action': 'Microsoft.App/jobs/start/action',
               'microsoft.app/jobs/delete': 'Microsoft.App/jobs/delete'}
    if operation not in allowed:
        return None
    result = {'operation': allowed[operation]}
    for key in ('status', 'subStatus'):
        value = row.get(key, {}).get('value')
        if value in ('Started', 'Accepted', 'Succeeded', 'Failed', 'BadRequest', 'Forbidden', 'Conflict', 'OK', 'Created'):
            result[key] = value
    for key in ('correlationId', 'eventDataId'):
        if isinstance(row.get(key), str) and re.fullmatch('[a-fA-F0-9-]{36}', row[key]):
            result[key] = row[key]
    stamp = row.get('eventTimestamp', '')
    if re.fullmatch(r'\d{4}-\d\d-\d\dT[\d:.]+Z', stamp):
        result['eventTimestamp'] = stamp
    message = row.get('properties', {}).get('statusMessage', '')
    if isinstance(message, dict):
        message = json.dumps(message)
    if isinstance(message, str) and len(message) <= 262144:
        result['safeError'] = safe_azure_error(message)
    return result


def reconcile(controller, start_time):
    # inspect is strictly read-only; a missing namespace is allowed only after explicit ARM guards.
    controller.inspect(True)
    controller.stage = 'READ_ONLY_OPERATION_JOURNAL'
    c.need(c.JOURNAL.exists(), 'JOURNAL_REQUIRED_DO_NOT_RECREATE')
    original = c.JOURNAL.read_bytes()
    state = c.receipts.parse(original)
    c.need(state.get('image') == controller.manifest['image'], 'JOURNAL_IMAGE_MISMATCH')
    controller.state = state
    controller.pre_execution_absence()
    operations = [{'operation': 'CONFIGURE_SEED', 'outcome': state['operations'][0]['outcome']}]
    prior_error = state['operations'][0].get('safeError', {})
    if isinstance(prior_error, dict):
        if prior_error.get('httpStatus') in (400, 401, 403, 404, 409, 429, 500, 503):
            operations[0]['httpStatus'] = prior_error['httpStatus']
    # No raw journal/public challenge/response/request bodies are printed.
    print(json.dumps({'journalSha256': hashlib.sha256(original).hexdigest(),
                      'journalPreserved': True, 'knownExecutionIds': False,
                      'jobAbsent': True, 'legacyDeploymentsAbsent': True,
                      'operations': operations,
                      'putOutcome': 'REQUIRES_MATCHED_ACTIVITY_EVIDENCE', 'automaticReplay': False}))
    controller.stage = 'READ_ONLY_JOB_WRITE_ACTIVITY'
    rows = controller.guard.az(['monitor', 'activity-log', 'list', '--subscription', c.SUB,
        '--resource-id', c.JOB, '--start-time', start_time, '--max-events', '1000'])
    c.need(isinstance(rows, list) and len(rows) < 1000, 'ACTIVITY_WINDOW_INCOMPLETE_NARROW_TIME_RANGE')
    events = [event for row in rows if (event := safe_event(row)) is not None]
    print(json.dumps({'jobActivityEvents': events, 'matchedPutRejectionConfirmed': False,
                      'note': 'Match original attempt UTC and correlation ID; missing events are not proof of rejection'}))
    controller.production()
    c.need(c.JOURNAL.read_bytes() == original, 'JOURNAL_CHANGED_CONCURRENTLY')
    controller.stage = 'READ_ONLY_FINAL_HEALTH'
    with urllib.request.urlopen(c.HEALTH, timeout=15) as response:
        c.need(response.status == 200, 'HEALTH_NOT_200')
    print('READ_ONLY_RECONCILIATION_COMPLETE; PRODUCTION_METADATA_UNCHANGED; HEALTH_200; NO_REPLAY')


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--start-time', required=True, help='UTC before original PUT, e.g. 2026-11-27T00:00:00Z')
    args = p.parse_args()
    c.need(re.fullmatch(r'\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ', args.start_time) is not None, 'UTC_START_TIME_REQUIRED')
    controller = None
    try:
        manifest, templates = c.load()
        controller = c.Controller(manifest, templates)
        controller.arm = ReadOnlyArm(controller.arm)
        reconcile(controller, args.start_time)
    except (Exception, KeyboardInterrupt) as error:
        category = str(error) if isinstance(error, (RuntimeError, c.receipts.ReceiptError, TransportError)) and re.fullmatch('[A-Z0-9_]{1,100}', str(error)) else 'READ_UNAVAILABLE_OR_RESPONSE_INVALID'
        print(json.dumps({'status': 'STOP', 'stage': controller.stage if controller else 'LOCAL_LOAD',
                          'category': category, 'exceptionType': type(error).__name__,
                          'safeError': error.safe if isinstance(error, TransportError) else {},
                          'azureMutationSubmittedByThisCommand': False,
                          'priorWriteOutcome': 'NOT_RESOLVED_BY_FAILURE'}))
        raise SystemExit(1) from None


if __name__ == '__main__':
    main()
