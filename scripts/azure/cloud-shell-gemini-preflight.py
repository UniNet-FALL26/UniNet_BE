"""Cloud Shell read-only preflight. No token export, listSecrets, PATCH or root .env access."""
import importlib.util
import json
import subprocess
from pathlib import Path

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('safe_metadata', HERE / 'inspect-env-production-readonly-20261127.py')
m = importlib.util.module_from_spec(spec)
spec.loader.exec_module(m)
EXPECTED = {'dockerio-trangtanduoc', 'jwt-signing-key', 'neon-connection',
            'uninet-cloudinary-apikey-20261127p1', 'uninet-cloudinary-apisecret-20261127p1',
            'uninet-cloudinary-cloudname-20261127p1'}
CANDIDATE = 'uninet-gemini-apikey-20261127r1'
REVISION = 'uninet-backend-api--0000003'
FLAGS = ('BackgroundWorkers__Enabled', 'GitHubSync__Enabled', 'GitHubSync__ManualEnqueueEnabled',
         'GitHubSync__ScopedManual__Enabled', 'GitHubApp__Enabled', 'GitHubApp__ValidateDeployment',
         'AssessorOnboarding__Enabled', 'VerificationWorker__Enabled')


def need(condition, category):
    if not condition:
        raise m.AuditError(category)


def main():
    stage = 'AUTH_AND_METADATA'
    try:
        result = m.audit()
        need(result.get('subscriptionVerified'), 'SUBSCRIPTION_NOT_VERIFIED')
        need(result.get('azureMetadataVerdict') == 'VERIFIED', result.get('readErrorCategory', 'METADATA_NOT_VERIFIED'))
        a = result['app']
        stage = 'EXACT_BASELINE'
        need(a['latestRevisionName'] == a['latestReadyRevisionName'] == REVISION, 'REVISION_DRIFT')
        need(a['provisioningState'] == 'Succeeded', 'APP_NOT_STABLE')
        need(set(a['secretNames']) == EXPECTED and len(a['secretNames']) == 6, 'SECRET_NAMES_DRIFT')
        active = [r for r in result['revisions'] if r['active']]
        need(len(active) == 1 and active[0]['name'] == REVISION and active[0]['healthState'] == 'Healthy', 'ACTIVE_REVISION_MISMATCH')
        replicas = active[0]['replicasMetadata']
        need(len(replicas) == 1, 'REPLICA_COUNT_MISMATCH')
        need(all(c.get('ready') and c.get('started') and c.get('restartCount') == 0
                 for r in replicas for c in r['containers']) and replicas[0]['containers'], 'REPLICA_NOT_READY_OR_RESTARTED')
        env = {x['name']: x for x in a['containers'][0]['env']}
        need(all(env.get(f, {}).get('safeValue') == 'false' for f in FLAGS), 'WORKER_FLAGS_NOT_OFF')
        adjustment = env.get('GitHubSync__AdjustmentExecutionEnabled')
        need(adjustment is None or adjustment.get('safeValue') == 'false', 'ADJUSTMENT_ENABLED')
        need(not a['volumes'] and not a['containers'][0]['volumeMounts'], 'UNEXPECTED_VOLUME')
        need(result['publicHttp']['healthHttpStatus'] == 200, 'HEALTH_FAILED')
        stage = 'CANDIDATE_REFERENCE_CHECK'
        raw = m.get(m.APP + m.API)
        need(CANDIDATE not in json.dumps(raw['properties']['configuration']), 'CANDIDATE_REFERENCED')
        for revision in m.pages(m.APP + '/revisions' + m.API):
            need(CANDIDATE not in json.dumps(revision['properties'].get('template', {})), 'REVISION_REFERENCES_CANDIDATE')
        stage = 'COMPETING_DEPLOYMENTS'
        url = m.BASE + '/providers/Microsoft.Resources/deployments?api-version=2022-09-01'
        p = subprocess.run(['az', 'rest', '--method', 'get', '--url', url, '--only-show-errors', '-o', 'json'],
                           capture_output=True, text=True, timeout=45)
        need(p.returncode == 0, 'DEPLOYMENTS_READ_FAILED_RESPONSE_WITHHELD')
        deployments = json.loads(p.stdout)
        need(not deployments.get('nextLink'), 'DEPLOYMENTS_INCOMPLETE')
        need(all(x['properties']['provisioningState'] in ('Succeeded', 'Failed', 'Canceled')
                 for x in deployments['value']), 'COMPETING_DEPLOYMENT')
        stage = 'FINAL_STABILITY'
        need(m.snapshot(m.get(m.APP + m.API)) == a, 'APP_DRIFT_DURING_PREFLIGHT')
        print(json.dumps({'status': 'CLOUD_SHELL_READ_PREFLIGHT_PASS', 'revision': REVISION,
                          'sixSecretsConfirmed': True, 'candidateAbsentAndUnreferenced': True,
                          'competingDeployments': False, 'replicas': replicas, 'workersOff': True,
                          'health': 200, 'azureWrites': 0, 'secretValuesRead': False,
                          'localWindowsJournals': 'MUST_VERIFY_ON_WINDOWS_BEFORE_WRITE',
                          'secretTransfer': 'NOT_PERFORMED', 'mutationAuthorizedByThisScript': False}))
    except Exception as error:
        print(json.dumps({'status': 'STOP', 'stage': stage, 'exceptionType': type(error).__name__,
                          'safeCategory': str(error) if isinstance(error, m.AuditError) else 'RESPONSE_OR_TRANSPORT_UNAVAILABLE',
                          'rawErrorWithheld': True, 'azureWrites': 0}))
        raise SystemExit(1)


if __name__ == '__main__':
    main()
