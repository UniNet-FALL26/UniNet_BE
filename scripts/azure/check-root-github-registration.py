"""GET-only App registration verification. Root .env only; output is safe booleans/statuses."""
import base64
import json
import time
import urllib.error
import urllib.request
from pathlib import Path

from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import padding, rsa

ROOT = Path(__file__).resolve().parents[2]
ORIGIN = 'https://uninet-pearl.vercel.app'
BACKEND = 'https://uninet-backend-api.bravemoss-bc939933.southeastasia.azurecontainerapps.io'


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise RuntimeError('REDIRECT_REJECTED')


def main():
    values = {}
    wanted = {'githubapp__appid', 'githubapp__clientid', 'githubapp__clientsecret',
              'githubapp__privatekeypath', 'githubapp__privatekeypem', 'githubapp__webhooksecret',
              'github__clientid', 'github__clientsecret'}
    for raw in (ROOT / '.env').read_text(encoding='utf-8-sig').splitlines():
        line = raw.strip()
        if line.startswith('export '): line = line[7:].lstrip()
        name, sep, value = line.partition('=')
        name = name.strip().lower()
        if not sep or name not in wanted: continue
        value = value.strip()
        if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'": value = value[1:-1]
        values[name] = value
    result = {'source': 'ROOT_ENV_ONLY', 'rootPresence': {k: bool(values.get(k)) for k in sorted(wanted)},
              'azureWrites': 0, 'providerWrites': 0, 'installationTokensIssued': 0,
              'oauthClientSecretValidity': 'NOT_VERIFIABLE_BY_THIS_READ_ONLY_APP_JWT_CHECK'}
    pem = values.get('githubapp__privatekeypem')
    if not pem:
        path = Path(values.get('githubapp__privatekeypath', ''))
        if not path.is_absolute(): path = ROOT / 'UniNet.API' / path
        if path.suffix.lower() != '.pem' or not path.is_file() or path.stat().st_size > 65536:
            raise RuntimeError('ROOT_APP_PEM_UNAVAILABLE')
        pem = path.read_text(encoding='utf-8-sig')
    key = serialization.load_pem_private_key(pem.encode(), password=None)
    if not isinstance(key, rsa.RSAPrivateKey) or key.key_size < 2048: raise RuntimeError('APP_KEY_INVALID')
    def enc(value): return base64.urlsafe_b64encode(value).decode().rstrip('=')
    unsigned = enc(b'{"alg":"RS256","typ":"JWT"}') + '.' + enc(json.dumps(
        {'iss': values['githubapp__clientid'], 'iat': int(time.time()) - 60, 'exp': int(time.time()) + 300}, separators=(',', ':')).encode())
    token = unsigned + '.' + enc(key.sign(unsigned.encode(), padding.PKCS1v15(), hashes.SHA256()))
    opener = urllib.request.build_opener(NoRedirect())
    for suffix in ('/app', '/app/hook/config'):
        request = urllib.request.Request('https://api.github.com' + suffix, method='GET', headers={
            'Authorization': 'Bearer ' + token, 'User-Agent': 'UniNet-ReadOnly-Registration-Check',
            'Accept': 'application/vnd.github+json', 'X-GitHub-Api-Version': '2022-11-28'})
        try:
            with opener.open(request, timeout=20) as response:
                raw = response.read(262145)
                if len(raw) > 262144: raise RuntimeError('RESPONSE_TOO_LARGE')
                data = json.loads(raw)
                if suffix == '/app':
                    homepage = str(data.get('external_url', '')).rstrip('/')
                    result['app'] = {'http': response.status,
                                     'appIdMatchesRoot': str(data.get('id')) == values['githubapp__appid'],
                                     'homepageMatchesVercel': homepage == ORIGIN,
                                     'clientIdMatchesRootIfReturned': data.get('client_id') == values['githubapp__clientid'] if data.get('client_id') else 'NOT_RETURNED',
                                     'permissions': {k: v for k, v in data.get('permissions', {}).items() if v in ('read', 'write')},
                                     'events': data.get('events', [])}
                else:
                    result['hook'] = {'http': response.status, 'webhookUrlMatchesAzure': data.get('url') == BACKEND + '/api/webhooks/github/app',
                                      'sslVerificationEnabled': str(data.get('insecure_ssl')) == '0',
                                      'secretMatch': 'UNKNOWN_NOT_READ_OR_COMPARED'}
        except urllib.error.HTTPError as error:
            result[suffix] = {'http': error.code, 'rawErrorWithheld': True}
    print(json.dumps(result, indent=2))


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        print(json.dumps({'status': 'NOT_VERIFIED', 'exceptionType': type(error).__name__, 'rawErrorWithheld': True,
                          'azureWrites': 0, 'providerWrites': 0}))
        raise SystemExit(1)
