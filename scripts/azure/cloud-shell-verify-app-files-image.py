"""Anonymous registry GET verification; fixed published tag/hash; no Azure calls or writes."""
import hashlib
import io
import json
import re
import tarfile
import urllib.error
import urllib.request

REPO = 'trangtanduoc/uninet-dp-rehearsal'
TAG = 'app-files-v1-20261128-002012-1671c9e1ac-29ba66'
ASSEMBLY = '8246a82ec68c9d72a7a73af80a65e81e9d7235e6da025b96b2dac0f4b588d424'


def need(ok, code):
    if not ok: raise RuntimeError(code)


class Redirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, url):
        from urllib.parse import urlparse
        p = urlparse(url)
        need(p.scheme == 'https' and not p.username and not p.password, 'UNSAFE_BLOB_REDIRECT')
        # Registry blob CDN redirects are allowed over TLS; never forward bearer credentials.
        return urllib.request.Request(url, headers={'User-Agent': 'UniNet-Anonymous-Image-Verification'}, method='GET')


def main():
    stage = 'ANONYMOUS_PULL_TOKEN'
    try:
        with urllib.request.urlopen('https://auth.docker.io/token?service=registry.docker.io&scope=repository:' + REPO + ':pull', timeout=30) as r:
            token = json.load(r)['token']
        opener = urllib.request.build_opener(Redirect())
        def get(path, limit):
            req = urllib.request.Request('https://registry-1.docker.io/v2/' + REPO + '/' + path,
                headers={'Authorization': 'Bearer ' + token, 'Accept': 'application/vnd.oci.image.manifest.v1+json,application/vnd.docker.distribution.manifest.v2+json'})
            with opener.open(req, timeout=60) as r:
                b = r.read(limit + 1)
                need(len(b) <= limit, 'RESPONSE_BOUND_EXCEEDED')
                return b, r.headers.get('Docker-Content-Digest')
        stage = 'MANIFEST'
        raw, header = get('manifests/' + TAG, 1048576)
        digest = 'sha256:' + hashlib.sha256(raw).hexdigest()
        need(digest == header, 'MANIFEST_DIGEST_MISMATCH')
        manifest = json.loads(raw); need('manifests' not in manifest, 'UNEXPECTED_INDEX')
        stage = 'CONFIG'
        raw, _ = get('blobs/' + manifest['config']['digest'], 1048576)
        need('sha256:' + hashlib.sha256(raw).hexdigest() == manifest['config']['digest'], 'CONFIG_DIGEST_MISMATCH')
        config = json.loads(raw)
        need(config['os'] == 'linux' and config['architecture'] == 'amd64', 'PLATFORM_MISMATCH')
        need(config['config']['User'] == '1654:1654', 'USER_MISMATCH')
        need(config['config']['Entrypoint'] == ['dotnet', 'DpAppFilesCompat.dll'] or
             config['config']['Entrypoint'] == ['dotnet', '/app/DpAppFilesCompat.dll'], 'ENTRYPOINT_MISMATCH')
        need(not any(re.search(r'(?i)ConnectionStrings|Jwt|GitHub|Password|Secret|Token|SYNTHETIC_|Neon', x.split('=', 1)[0]) for x in config['config'].get('Env', [])), 'UNEXPECTED_ENV')
        found = False; layer_results = []
        for index, layer in enumerate(manifest['layers']):
            stage = 'LAYER_' + str(index)
            raw, _ = get('blobs/' + layer['digest'], 180 * 1024 * 1024)
            need('sha256:' + hashlib.sha256(raw).hexdigest() == layer['digest'], 'LAYER_DIGEST_MISMATCH')
            count = 0
            with tarfile.open(fileobj=io.BytesIO(raw), mode='r:*') as archive:
                for member in archive:
                    count += 1
                    name = member.name.lower()
                    # Base images legitimately contain public CA certificates; do not flag them as App private keys.
                    need(not re.search(r'(^|/)\.env($|\.)|(^|/)key-[a-f0-9-]+\.xml$|\.pfx$|\.dpapi$|uninet\.api\.dll|synthetic-state\.json|(^|/)appsettings.*\.json$', name), 'FORBIDDEN_IMAGE_ARTIFACT')
                    if name.startswith(('app/', './app/')):
                        need(not re.search(r'\.pem$|backup|receipt\.json', name), 'FORBIDDEN_APP_ARTIFACT')
                    if member.isfile() and member.size <= 1048576 and name.endswith(('.pem', '.key')):
                        data = archive.extractfile(member).read()
                        need(not re.search(b'-----BEGIN (?:RSA |EC |ENCRYPTED )?PRIVATE KEY-----', data), 'PRIVATE_KEY_IN_IMAGE')
                    if name.endswith('/dpappfilescompat.dll'):
                        need(not found and hashlib.sha256(archive.extractfile(member).read()).hexdigest() == ASSEMBLY, 'ASSEMBLY_MISMATCH')
                        found = True
            layer_results.append({'digest': layer['digest'], 'entries': count, 'verified': True})
        need(found, 'ASSEMBLY_ABSENT')
        raw, _ = get('manifests/' + digest, 1048576)
        need('sha256:' + hashlib.sha256(raw).hexdigest() == digest, 'PINNED_PULL_MISMATCH')
        print(json.dumps({'status': 'REGISTRY_VERIFICATION_PASS', 'tag': TAG, 'image': 'docker.io/' + REPO + '@' + digest,
                          'publisherAssemblyMatched': True, 'platform': 'linux/amd64', 'user': '1654:1654',
                          'entrypoint': config['config']['Entrypoint'], 'layers': layer_results,
                          'anonymousPull': True, 'productionArtifactsDetected': False, 'azureWrites': 0}))
    except Exception as e:
        print(json.dumps({'status': 'STOP_REGISTRY_VERIFICATION', 'stage': stage, 'exceptionType': type(e).__name__,
                          'httpStatus': getattr(e, 'code', None), 'rawErrorWithheld': True, 'azureWrites': 0}))


if __name__ == '__main__': main()
