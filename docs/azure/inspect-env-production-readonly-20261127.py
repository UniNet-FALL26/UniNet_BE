"""Read-only Azure configuration metadata audit. No secrets/listKeys/logs/DB/runtime exec.
Run with Python3 in an authenticated Cloud Shell. Output is sanitized JSON only.
"""
import datetime
import json
import os
import re
import shutil
import subprocess
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

SUB = '395259d2-88e2-44e1-8d0e-4d0c4973fde7'
BASE = f'https://management.azure.com/subscriptions/{SUB}/resourceGroups/rg-uninet-student'
APP = BASE + '/providers/Microsoft.App/containerApps/uninet-backend-api'
ENV = BASE + '/providers/Microsoft.App/managedEnvironments/uninet-env'
API = '?api-version=2024-03-01'
PUBLIC = 'https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io'
SAFE_SCALARS = {'ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT', 'ASPNETCORE_URLS', 'ASPNETCORE_HTTP_PORTS', 'PORT',
    'UNINET_SKIP_LOCAL_ENV_FILE', 'BackgroundWorkers__Enabled', 'GitHubE2E__DisableUnrelatedWorkers',
    'GitHubSync__Enabled', 'GitHubSync__ManualEnqueueEnabled', 'GitHubSync__ScopedManual__Enabled',
    'GitHubSync__AdjustmentExecutionEnabled', 'GitHubApp__Enabled', 'GitHubApp__ValidateDeployment',
    'AssessorOnboarding__Enabled', 'VerificationWorker__Enabled', 'AssessorOnboarding__MailProvider'}
SAFE_URLS = {'GitHub__CallbackUrl', 'GitHubApp__CallbackUrl', 'AssessorOnboarding__PublicBaseUrl',
             'GitHub__ApiBaseUrl', 'GitHub__AuthorizationEndpoint', 'GitHub__TokenEndpoint'}
SAFE_PATHS = {'GitHub__KeyRingPath', 'GitHub__KeyRingCertificatePath', 'GitHubApp__PrivateKeyPath',
              'AssessorOnboarding__KeyRingPath', 'AssessorOnboarding__StoragePath'}


class AuditError(RuntimeError):
    pass


def az_read(args):
    # Only read operations; no auth token retrieval, exec, secret listing, deployment or diagnostics queries.
    if args[:3] != ['account', 'show', '--subscription'] and args[:3] != ['rest', '--method', 'get']:
        raise AuditError('READ_COMMAND_REJECTED')
    if args[0] == 'rest':
        url = args[args.index('--url') + 1]
        if not (url.startswith(APP + '/') or url.startswith(APP + '?') or url == ENV + API):
            raise AuditError('RESOURCE_SCOPE_REJECTED')
        if re.search('secret|listKeys|exec|logs', urllib.parse.urlparse(url).path, re.I):
            raise AuditError('SENSITIVE_ROUTE_REJECTED')
    try:
        cli = [shutil.which('az') or 'az']
        if os.name == 'nt' and cli[0].lower().endswith('.cmd'):
            # Bypass cmd.exe safely; use the same bundled interpreter/module as official az.cmd.
            python = Path(cli[0]).parent.parent / 'python.exe'
            if not python.is_file():
                raise AuditError('CLIENT_INTERPRETER_UNAVAILABLE')
            cli = [str(python), '-IBm', 'azure.cli']
        r = subprocess.run([*cli, *args, '--only-show-errors', '-o', 'json'], capture_output=True,
                           text=True, encoding='utf-8', errors='replace', timeout=40)
    except subprocess.TimeoutExpired:
        raise AuditError('CLIENT_TIMEOUT_NOT_ABSENCE') from None
    except OSError:
        raise AuditError('CLIENT_UNAVAILABLE') from None
    if r.returncode:
        # stderr is inspected in RAM, never printed: it may contain request/response/config fragments.
        e = r.stderr.lower()
        category = 'AZURE_READ_REJECTED_OR_UNAVAILABLE'
        if any(x in e for x in ('tls', 'ssl', 'handshake', 'connection reset', 'connection aborted')):
            category = 'TLS_OR_TRANSPORT_FAILURE'
        elif any(x in e for x in ('authorizationfailed', 'forbidden', 'status code: 403')):
            category = 'READ_PERMISSION_DENIED'
        elif any(x in e for x in ('az login', 'authentication', 'expired', 'interaction_required')):
            category = 'AUTHENTICATION_REQUIRED_OR_EXPIRED'
        raise AuditError(category)
    try:
        return json.loads(r.stdout)
    except (ValueError, TypeError):
        raise AuditError('INVALID_JSON_RESPONSE') from None


def get(url):
    return az_read(['rest', '--method', 'get', '--url', url])


def pages(url):
    result, seen = [], set()
    while url:
        if url in seen or len(seen) >= 20:
            raise AuditError('PAGINATION_NOT_VERIFIED')
        seen.add(url)
        value = get(url)
        if not isinstance(value.get('value'), list):
            raise AuditError('LIST_RESPONSE_NOT_VERIFIED')
        result.extend(value['value'])
        url = value.get('nextLink')
    return result


def safe_url(value):
    if not isinstance(value, str):
        return None
    p = urllib.parse.urlparse(value)
    if p.scheme in ('http', 'https', 'ws', 'wss', 'exp') and not p.username and not p.password and not p.query and not p.fragment:
        return value
    return '[REDACTED_OR_INVALID_URL]'


def safe_mount_options(value):
    if value is None:
        return None
    pattern = r'(?:uid=\d+|gid=\d+|dir_mode=0[0-7]{3}|file_mode=0[0-7]{3}|vers=3(?:\.\d+){0,2}|cache=(?:strict|none|loose)|actimeo=\d+|nosharesock|nobrl)'
    if isinstance(value, str) and all(re.fullmatch(pattern, x) for x in value.split(',')):
        return value
    return '[UNEXPECTED_MOUNT_OPTIONS_REDACTED]'


def sanitize_env(items, secrets):
    output = []
    for item in items:
        name = item.get('name', '')
        row = {'name': name, 'canonical': name.replace('__', ':'),
               'kind': 'secretRef' if item.get('secretRef') else 'literal',
               'present': bool(item.get('secretRef')) or bool(item.get('value'))}
        if item.get('secretRef'):
            row.update(secretRef=item['secretRef'], referenceExists=item['secretRef'] in secrets)
        elif name in SAFE_SCALARS:
            v = item.get('value')
            # Even safe-named fields can contain an accidentally pasted credential: restrict values.
            if isinstance(v, str) and (v.lower() in ('true', 'false', 'production', 'development', 'e2e', 'staging', 'smtp', 'brevo')
                    or v.isdigit() or re.fullmatch(r'https?://(?:localhost|0\.0\.0\.0|\[::\]):\d{1,5}', v)):
                row['safeValue'] = v
            else:
                row['valueState'] = 'EMPTY_OR_UNEXPECTED_VALUE_REDACTED'
        elif name in SAFE_URLS or name.startswith(('Cors__Origins__', 'GitHub__ReturnTargets__', 'GitHubApp__ReturnTargets__')):
            row['safeValue'] = safe_url(item.get('value'))
        elif name in SAFE_PATHS:
            v = item.get('value')
            row['pathState'] = 'LINUX_ABSOLUTE' if isinstance(v, str) and v.startswith('/') else 'RELATIVE_OR_NON_LINUX_OR_EMPTY'
            # Do not echo paths from secret-adjacent settings.
        output.append(row)
    return output


def container_meta(container, secrets):
    return {'name': container.get('name'), 'image': container.get('image'),
            'env': sanitize_env((container.get('env', []) or []), secrets),
            'resources': {k: (container.get('resources', {}) or {}).get(k) for k in ('cpu', 'memory')},
            'commandPresent': bool(container.get('command')), 'argsPresent': bool(container.get('args')),
            'volumeMounts': [{k: m.get(k) for k in ('volumeName', 'mountPath', 'subPath')}
                             for m in (container.get('volumeMounts', []) or [])],
            'probes': [{'type': p.get('type'), 'httpGet': {k: ((p.get('httpGet', {}) or {}) or {}).get(k) for k in ('port', 'scheme')},
                        'wellKnownPath': ((p.get('httpGet', {}) or {}) or {}).get('path') if ((p.get('httpGet', {}) or {}) or {}).get('path') in ('/health', '/health/live', '/health/ready', '/') else None,
                        'tcpSocket': {'port': ((p.get('tcpSocket', {}) or {}) or {}).get('port')},
                        'initialDelaySeconds': p.get('initialDelaySeconds'), 'periodSeconds': p.get('periodSeconds')}
                       for p in (container.get('probes', []) or [])]}


def snapshot(app):
    p = app['properties']
    cfg, template = p['configuration'], p['template']
    secrets = {x['name'] for x in (cfg.get('secrets', []) or [])}
    return {'latestRevisionName': p.get('latestRevisionName'), 'latestReadyRevisionName': p.get('latestReadyRevisionName'),
        'provisioningState': p.get('provisioningState'), 'runningStatus': p.get('runningStatus'),
        'revisionMode': cfg.get('activeRevisionsMode'), 'secretNames': sorted(secrets),
        'containers': [container_meta(x, secrets) for x in (template.get('containers', []) or [])],
        'volumes': [{**{k: v.get(k) for k in ('name', 'storageType', 'storageName')}, 'mountOptions': safe_mount_options(v.get('mountOptions'))}
                    for v in (template.get('volumes', []) or [])],
        'scale': {k: (template.get('scale', {}) or {}).get(k) for k in ('minReplicas', 'maxReplicas')},
        'ingress': {k: (cfg.get('ingress', {}) or {}).get(k) for k in ('external', 'targetPort', 'transport', 'allowInsecure')},
        'traffic': [{k: t.get(k) for k in ('latestRevision', 'revisionName', 'weight')} for t in (cfg.get('ingress', {}) or {}).get('traffic', [])],
        'registries': [{k: x.get(k) for k in ('server', 'passwordSecretRef', 'identity')}
                       for x in (cfg.get('registries', []) or [])]}


def http_checks():
    result = {}
    try:
        with urllib.request.urlopen(PUBLIC + '/health', timeout=15) as r:
            result['healthHttpStatus'] = r.status
    except urllib.error.HTTPError as e:
        result['healthHttpStatus'] = e.code
    except (OSError, urllib.error.URLError):
        result['health'] = 'TRANSPORT_NOT_VERIFIED'
    cors = []
    for path in ('/api/auth/login', '/hubs/workspace/negotiate'):
        try:
            req = urllib.request.Request(PUBLIC + path, method='OPTIONS', headers={
                'Origin': 'http://localhost:8081', 'Access-Control-Request-Method': 'POST',
                'Access-Control-Request-Headers': 'content-type,authorization'})
            with urllib.request.urlopen(req, timeout=15) as r:
                cors.append({'path': path, 'httpStatus': r.status,
                    'allowOrigin': safe_url(r.headers.get('Access-Control-Allow-Origin')),
                    'allowCredentials': r.headers.get('Access-Control-Allow-Credentials') == 'true',
                    'requestedPostAllowed': 'POST' in (r.headers.get('Access-Control-Allow-Methods') or '')})
        except urllib.error.HTTPError as e:
            cors.append({'path': path, 'httpStatus': e.code})
        except (OSError, urllib.error.URLError):
            cors.append({'path': path, 'status': 'TRANSPORT_NOT_VERIFIED'})
    result['corsPreflights'] = cors
    return result


def audit():
    out = {'timestampUtc': datetime.datetime.now(datetime.timezone.utc).isoformat(), 'azureWrites': 0,
           'secretValuesRead': False, 'listSecretsCalled': False, 'databaseAccess': False}
    try:
        account = az_read(['account', 'show', '--subscription', SUB])
        if account.get('id') != SUB:
            raise AuditError('SUBSCRIPTION_MISMATCH')
        out['subscriptionVerified'] = True
        before = get(APP + API)
        before_snapshot = snapshot(before)
        out['app'] = before_snapshot
        ep = get(ENV + API)['properties']
        out['environment'] = {'provisioningState': ep.get('provisioningState'),
                              'workloadProfiles': ep.get('workloadProfiles'),
                              'loggingDestination': ep.get('appLogsConfiguration', {}).get('destination') if ep.get('appLogsConfiguration') else None}
        revision_rows = pages(APP + '/revisions' + API)
        active = [x for x in revision_rows if x['properties'].get('active')]
        out['revisionCount'] = len(revision_rows)
        out['revisions'] = []
        for rev in revision_rows:
            p = rev['properties']
            entry = {'name': rev['name'], **{k: p.get(k) for k in ('active', 'provisioningState', 'runningState', 'healthState', 'replicas', 'createdTime')}}
            if rev in active:
                secrets = set(before_snapshot['secretNames'])
                entry['containers'] = [container_meta(x, secrets) for x in (p.get('template', {}) or {}).get('containers', [])]
                replicas = pages(APP + '/revisions/' + rev['name'] + '/replicas' + API)
                entry['replicasMetadata'] = [{'name': x.get('name'), 'runningState': x.get('properties', {}).get('runningState'),
                    'containers': [{k: y.get(k) for k in ('name', 'ready', 'started', 'restartCount')}
                                   for y in (x.get('properties', {}).get('containers', []) or [])]} for x in replicas]
            out['revisions'].append(entry)
        out['metadataStableDuringRead'] = before_snapshot == snapshot(get(APP + API))
        out['azureMetadataVerdict'] = 'VERIFIED' if out['metadataStableDuringRead'] else 'DRIFT_NOT_VERIFIED'
    except (Exception, KeyboardInterrupt) as e:
        out['azureMetadataVerdict'] = 'NOT_VERIFIED'
        out['readErrorCategory'] = str(e) if isinstance(e, AuditError) else 'READ_OR_RESPONSE_UNAVAILABLE'
        out['exceptionType'] = type(e).__name__
    out['publicHttp'] = http_checks()
    return out


if __name__ == '__main__':
    print(json.dumps(audit(), indent=2))
