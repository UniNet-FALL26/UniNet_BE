"""Prepared transport: no write unless execute plus explicit approval assertions are supplied."""
import argparse
import copy
import json
import os
import ssl
import subprocess
import urllib.error
import urllib.request
from pathlib import Path

import gemini_secure_stage as s

STATE = Path.home() / '.uninet-gemini-stage-20261127r1'
PUBLIC = 'https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io'
FLAGS = ('BackgroundWorkers__Enabled', 'GitHubSync__Enabled', 'GitHubSync__ManualEnqueueEnabled',
         'GitHubSync__ScopedManual__Enabled', 'GitHubApp__Enabled', 'GitHubApp__ValidateDeployment',
         'AssessorOnboarding__Enabled', 'VerificationWorker__Enabled')


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise s.Stop('HTTP_REDIRECT_REJECTED')


def az(args):
    result = subprocess.run(['az', *args, '--only-show-errors', '-o', 'json'], capture_output=True,
                            text=True, timeout=45)
    s.need(result.returncode == 0, 'AZ_CREDENTIAL_OR_CONTEXT_UNAVAILABLE')
    return json.loads(result.stdout)


class Arm:
    def __init__(self):
        s.need(os.name == 'posix', 'CLOUD_SHELL_LINUX_REQUIRED')
        s.need(os.environ.get('AZURE_CLI_DISABLE_CONNECTION_VERIFICATION', '').lower() not in ('1', 'true'), 'TLS_BYPASS_ENV_REJECTED')
        account = az(['account', 'show'])
        s.need(account.get('id') == s.SUB and account.get('state') == 'Enabled', 'SUBSCRIPTION_MISMATCH')
        token = az(['account', 'get-access-token', '--subscription', s.SUB, '--resource', 'https://management.azure.com/'])
        s.need(token.get('subscription') == s.SUB and isinstance(token.get('accessToken'), str), 'TOKEN_SCOPE_MISMATCH')
        self.token = token['accessToken']
        self.opener = urllib.request.build_opener(NoRedirect(), urllib.request.HTTPSHandler(context=ssl.create_default_context()))
        self.patch_count = 0

    def request(self, method, url, body=None):
        read_urls = {s.APP + s.API, s.APP + '/revisions' + s.API,
                     s.APP + '/revisions/' + s.REV + '/replicas' + s.API,
                     s.BASE + '/providers/Microsoft.Resources/deployments?api-version=2022-09-01'}
        s.need((method == 'GET' and url in read_urls)
               or (method == 'POST' and url == s.APP + '/listSecrets' + s.API)
               or (method == 'PATCH' and url == s.APP + s.API), 'ARM_TARGET_REJECTED')
        if method == 'PATCH':
            s.need(self.patch_count == 0, 'PATCH_ALREADY_SUBMITTED')
            s.need(set(body) == {'properties'} and set(body['properties']) == {'configuration'}
                   and set(body['properties']['configuration']) == {'secrets'}, 'PATCH_SCOPE_REJECTED')
            s.need(set(s.secret_map(body['properties']['configuration']['secrets'])) == s.OLD | {s.NAME}, 'PATCH_SECRET_SET_REJECTED')
            self.patch_count += 1
        request = urllib.request.Request(url, data=s.canonical(body) if body is not None else None,
                  headers={'Authorization': 'Bearer ' + self.token, 'Content-Type': 'application/json'}, method=method)
        # Exactly one opener call; no SDK/HTTP retry policy, no redirect or TLS bypass.
        with self.opener.open(request, timeout=40) as response:
            s.need(response.status in (200, 201, 202, 204), 'HTTP_STATUS_REJECTED')
            content = response.read(4 * 1024 * 1024 + 1)
            s.need(len(content) <= 4 * 1024 * 1024, 'RESPONSE_TOO_LARGE')
            return json.loads(content) if content else {}

    def get(self, url):
        return self.request('GET', url)

    def secrets(self):
        return self.request('POST', s.APP + '/listSecrets' + s.API).get('value')

    def patch(self, body):
        self.request('PATCH', s.APP + s.API, body)

    def guard(self, expected_names):
        app = self.get(s.APP + s.API)
        p = app['properties']
        s.need(app['id'].lower() == s.APP.removeprefix('https://management.azure.com').lower(), 'RESOURCE_ID_MISMATCH')
        s.need(p['provisioningState'] == 'Succeeded' and p['latestRevisionName'] == p['latestReadyRevisionName'] == s.REV, 'REVISION_NOT_APPROVED')
        names = [x['name'] for x in p['configuration']['secrets']]
        s.need(set(names) == expected_names and len(names) == len(expected_names), 'SECRET_NAMES_MISMATCH')
        containers = p['template']['containers']
        s.need(len(containers) == 1 and containers[0]['name'] == 'uninet-backend-api', 'CONTAINER_TOPOLOGY_MISMATCH')
        env = {x['name']: x for x in containers[0]['env']}
        s.need(all(env.get(f, {}).get('value') == 'false' and not env[f].get('secretRef') for f in FLAGS), 'WORKERS_NOT_OFF')
        s.need(env.get('GitHubSync__AdjustmentExecutionEnabled', {'value': 'false'}).get('value') == 'false', 'ADJUSTMENT_NOT_OFF')
        s.need(env.get('ConnectionStrings__UniNet', {}).get('secretRef') == 'neon-connection'
               and env.get('Jwt__Key', {}).get('secretRef') == 'jwt-signing-key', 'CORE_REFERENCE_MISMATCH')
        s.need(not p['template'].get('volumes') and not containers[0].get('volumeMounts'), 'UNEXPECTED_VOLUME')
        config = copy.deepcopy(p['configuration'])
        config.pop('secrets', None)
        s.need(s.NAME not in json.dumps(config), 'CONFIG_REFERENCES_CANDIDATE')
        revs = self.get(s.APP + '/revisions' + s.API)
        s.need(not revs.get('nextLink'), 'REVISIONS_INCOMPLETE')
        active = [r for r in revs['value'] if r['properties'].get('active')]
        s.need(len(active) == 1 and active[0]['name'] == s.REV and active[0]['properties']['healthState'] == 'Healthy', 'ACTIVE_REVISION_MISMATCH')
        s.need(all(s.NAME not in json.dumps(r['properties'].get('template')) for r in revs['value']), 'REVISION_REFERENCES_CANDIDATE')
        replicas = self.get(s.APP + '/revisions/' + s.REV + '/replicas' + s.API)
        s.need(not replicas.get('nextLink') and len(replicas['value']) == 1, 'REPLICA_COUNT_MISMATCH')
        replica = replicas['value'][0]
        cs = replica['properties'].get('containers', [])
        s.need(len(cs) == 1 and all(c.get('ready') and c.get('started') and c.get('restartCount') == 0 for c in cs), 'REPLICA_NOT_READY_OR_RESTARTED')
        deployments = self.get(s.BASE + '/providers/Microsoft.Resources/deployments?api-version=2022-09-01')
        s.need(not deployments.get('nextLink'), 'DEPLOYMENTS_INCOMPLETE')
        s.need(all(d['properties']['provisioningState'] in ('Succeeded', 'Failed', 'Canceled') for d in deployments['value']), 'COMPETING_DEPLOYMENT')
        with self.opener.open(PUBLIC + '/health', timeout=20) as health:
            s.need(health.status == 200, 'HEALTH_FAILED')
        # Full desired runtime state stays in RAM; only its digest is persisted.
        snapshot = {'template': p['template'], 'configuration': config, 'revision': s.REV,
                    'revisions': sorted(r['name'] for r in revs['value']), 'replica': replica['name'],
                    'containers': [{k: c.get(k) for k in ('name', 'ready', 'started', 'restartCount')} for c in cs]}
        return snapshot


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('mode', choices=('init', 'preflight', 'execute', 'inspect'))
    parser.add_argument('--envelope', type=Path)
    parser.add_argument('--expected-envelope-sha256')
    parser.add_argument('--approve-one-gemini-patch', action='store_true')
    parser.add_argument('--exclusive-window-confirmed', action='store_true')
    parser.add_argument('--windows-journals-verified', action='store_true')
    args = parser.parse_args()
    s.need(os.name == 'posix', 'CLOUD_SHELL_LINUX_REQUIRED')
    s.need(not STATE.is_symlink(), 'STATE_SYMLINK_REJECTED')
    if args.mode == 'init':
        # Trusted ARM preflight first; no new Azure resources or configuration writes.
        Arm().guard(s.OLD)
        req = s.initialize(STATE)
        print(json.dumps({'status': 'LOCAL_TRANSFER_REQUEST_CREATED', 'fingerprint': req['fingerprint'],
                          'operationId': req['operationId'], 'requestFile': str(STATE / 'transfer-request.json'), 'azureWrites': 0}))
        return
    if args.mode == 'preflight':
        Arm().guard(s.OLD)
        print(json.dumps({'status': 'FRESH_CLOUD_PREFLIGHT_PASS', 'azureWrites': 0, 'candidateAbsent': True}))
        return
    s.need(args.envelope and args.expected_envelope_sha256, 'ENVELOPE_AND_INDEPENDENT_HASH_REQUIRED')
    s.need(args.envelope.is_file() and not args.envelope.is_symlink() and args.envelope.stat().st_size <= 32768, 'ENVELOPE_FILE_REJECTED')
    envelope = json.loads(args.envelope.read_bytes())
    if args.mode == 'execute':
        s.need(args.approve_one_gemini_patch and args.exclusive_window_confirmed and args.windows_journals_verified, 'EXPLICIT_TRANSPORT_APPROVAL_AND_WINDOWS_GUARDS_REQUIRED')
        # Authentication failure before engine means no intent/PATCH; envelope validated again inside.
        result = s.execute(STATE, envelope, args.expected_envelope_sha256, Arm())
    else:
        result = s.inspect(STATE, envelope, args.expected_envelope_sha256, Arm())
    print(json.dumps(result))


if __name__ == '__main__':
    try:
        main()
    except BaseException as error:
        if isinstance(error, SystemExit) and error.code == 0:
            raise
        print(json.dumps({'status': 'STOP_NO_REPLAY', 'exceptionType': type(error).__name__,
                          'category': str(error) if isinstance(error, s.Stop) else 'LOCAL_AUTH_TRANSPORT_OR_RESPONSE_FAILURE',
                          'rawErrorWithheld': True}))
        raise SystemExit(1)
