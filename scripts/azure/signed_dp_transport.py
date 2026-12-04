"""Bounded HTTPS transports. Storage key and ARM bearer remain in RAM; no retries."""
import base64
import datetime
import hashlib
import hmac
import json
import re
import subprocess
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET


class TransportError(RuntimeError):
    def __init__(self, category, safe=None):
        super().__init__(category)
        self.safe = safe or {}


# Never echo Azure message/statusMessage text: it may include the rejected secret value.
ERROR_CODES = frozenset(('BadRequest', 'InvalidRequestContent', 'InvalidParameterValue', 'InvalidParameter',
    'InvalidRequest', 'InvalidResource', 'InvalidResourceName', 'InvalidApiVersionParameter', 'InvalidTemplate',
    'InvalidResourceType', 'InvalidResourceLocation', 'InvalidResourceReference', 'MissingRequiredProperty',
    'MissingRequiredParameter', 'ResourceNotFound', 'ParentNotFound', 'ShareNotFound', 'DeploymentNotFound',
    'AuthorizationFailed', 'AuthenticationFailed', 'AuthorizationPermissionMismatch', 'RequestDisallowedByPolicy',
    'SubscriptionNotRegistered', 'NoRegisteredProviderFound', 'MissingSubscriptionRegistration',
    'ContainerAppSecretInvalid', 'ContainerAppSecretRefNotFound', 'ContainerAppEnvironmentNotFound',
    'ContainerAppJobInvalidConfiguration', 'ContainerAppInvalidMountOptions', 'ContainerAppInvalidVolume',
    'ContainerAppVolumeMountOptionsNotSupported',
    'InvalidJobConfiguration', 'Conflict', 'InternalServerError'))
FIELD = re.compile(r'^(?:properties\.)?(?:configuration(?:\.(?:secrets(?:\[\d+\])?(?:\.(?:name|value))?|triggerType|manualTriggerConfig(?:\.(?:parallelism|replicaCompletionCount))?|replicaTimeout|replicaRetryLimit))?|environmentId|workloadProfileName|template(?:\.(?:containers|volumes)(?:\[\d+\])?(?:\.(?:name|image|env(?:\[\d+\])?(?:\.(?:name|value|secretRef))?|resources(?:\.(?:cpu|memory))?|volumeMounts(?:\[\d+\])?(?:\.(?:mountPath|volumeName))?|storageType|storageName|mountOptions))?)?|location|apiVersion)$')


def safe_azure_error(data):
    """Allowlisted codes/field names only, for HTTP bodies and Activity Log statusMessage in RAM."""
    try:
        doc = json.loads(data)
        error = doc.get('error', doc)
        if not isinstance(error, dict):
            return {}
        result = {}
        code, target = error.get('code'), error.get('target')
        if code in ERROR_CODES:
            result['azureCode'] = code
        if isinstance(target, str) and FIELD.fullmatch(target):
            result['field'] = target
        details = [safe_azure_error(json.dumps(item)) for item in error.get('details', [])[:8]
                   if isinstance(item, dict)] if isinstance(error.get('details', []), list) else []
        if any(details):
            result['details'] = [item for item in details if item]
        return result
    except (ValueError, TypeError, AttributeError, RecursionError):
        return {}


def endpoint_kind(url):
    parsed = urllib.parse.urlparse(url)
    if parsed.hostname == 'management.azure.com':
        return 'ARM'
    if parsed.hostname == 'stuninetdp395259d2.file.core.windows.net':
        return 'FILE_RECEIPT' if parsed.path.endswith('.json') else 'FILE_RECEIPT_DIRECTORY' if '/receipts' in parsed.path else 'FILE_SHARE_METADATA'
    return 'OTHER'


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise TransportError("REDIRECT_REJECTED")


def request(method, url, headers, body=None, limit=262144, missing=False):
    try:
        with urllib.request.build_opener(NoRedirect()).open(
                urllib.request.Request(url, data=body, headers=headers, method=method), timeout=30) as response:
            data = response.read(limit + 1)
            if len(data) > limit:
                raise TransportError("RESPONSE_OVERSIZED")
            return response.status, data
    except urllib.error.HTTPError as error:
        data = error.read(limit + 1)
        if len(data) > limit:
            raise TransportError("RESPONSE_OVERSIZED") from None
        if missing and error.code == 404:
            return 404, data
        safe = {'httpStatus': error.code, 'endpointKind': endpoint_kind(url)}
        safe.update(safe_azure_error(data))
        raise TransportError("HTTP_REJECTED_" + str(error.code), safe) from None
    except (OSError, urllib.error.URLError):
        raise TransportError("TRANSPORT_UNCERTAIN") from None


class Arm:
    def __init__(self, subscription, base, job, account):
        self.subscription, self.base, self.job, self.account = subscription, base, job, account
        self.token = None

    def call(self, method, path, payload=None, missing=False):
        if not path.startswith(self.base + "/"):
            raise TransportError("ARM_SCOPE_REJECTED")
        url = "https://management.azure.com" + path
        route = path.split("?", 1)[0]
        if method == "PUT" and route != self.job:
            raise TransportError("WRITE_SCOPE_REJECTED")
        if method == "POST" and route not in (self.job + "/start", self.account + "/listKeys"):
            raise TransportError("ACTION_SCOPE_REJECTED")
        if method not in ("GET", "POST", "PUT"):
            raise TransportError("METHOD_REJECTED")
        if self.token is None:
            result = subprocess.run(["az", "account", "get-access-token", "--subscription", self.subscription,
                                     "--resource", "https://management.azure.com/", "--only-show-errors", "-o", "json"],
                                    capture_output=True, text=True, timeout=45)
            if result.returncode:
                raise TransportError("AUTH_UNAVAILABLE")
            doc = json.loads(result.stdout)
            if doc.get("subscription") != self.subscription or not doc.get("accessToken"):
                raise TransportError("AUTH_SCOPE_REJECTED")
            self.token = doc["accessToken"]
        body = json.dumps(payload).encode() if payload is not None else None
        status, data = request(method, url, {"Authorization": "Bearer " + self.token, "Content-Type": "application/json"}, body, missing=missing)
        if status == 404:
            try:
                code = json.loads(data)["error"]["code"]
            except (ValueError, TypeError, KeyError):
                raise TransportError("ABSENCE_NOT_VERIFIED") from None
            expected = "ResourceNotFound" if route == self.job else "DeploymentNotFound" if "/providers/Microsoft.Resources/deployments/" in route else None
            if expected is None or code != expected or method != "GET":
                raise TransportError("ABSENCE_NOT_VERIFIED")
            return None
        return json.loads(data) if data else {}


class ReceiptFiles:
    ACCOUNT = "stuninetdp395259d2"
    SHARE = "github-keyring"

    def __init__(self, key):
        self.key = base64.b64decode(key, validate=True)
        if len(self.key) != 64:
            raise TransportError("STORAGE_KEY_INVALID")

    def get(self, relative="", query=None, missing=False):
        # Only share metadata, or exact synthetic receipt files/directories. No key XML/state reads.
        if relative and not re.fullmatch(r"rehearsal/[a-f0-9]{32}/receipts(?:/uninet-dp-rehearsal-[a-z0-9-]{1,80}\.json)?", relative):
            raise TransportError("FILE_SCOPE_REJECTED")
        allowed = [{"restype": "share"}] if not relative else ([{"restype": "directory", "comp": "list"}] if not relative.endswith(".json") else [{}])
        query = query or {}
        if query not in allowed:
            raise TransportError("FILE_QUERY_REJECTED")
        path = "/" + self.SHARE + ("/" + relative if relative else "")
        date = datetime.datetime.now(datetime.timezone.utc).strftime("%a, %d %b %Y %H:%M:%S GMT")
        headers = {"x-ms-date": date, "x-ms-version": "2023-11-03"}
        canonical_headers = "".join(k + ":" + headers[k] + "\n" for k in sorted(headers))
        resource = "/" + self.ACCOUNT + path + "".join("\n" + k + ":" + query[k] for k in sorted(query))
        # GET + eleven empty standard-header fields, then canonical x-ms headers and resource.
        to_sign = "GET\n" + "\n" * 11 + canonical_headers + resource
        signature = base64.b64encode(hmac.new(self.key, to_sign.encode(), hashlib.sha256).digest()).decode()
        headers["Authorization"] = "SharedKey " + self.ACCOUNT + ":" + signature
        url = "https://" + self.ACCOUNT + ".file.core.windows.net" + path
        if query:
            url += "?" + urllib.parse.urlencode(query)
        status, data = request("GET", url, headers, limit=65536, missing=missing)
        if status == 404:
            try:
                root = ET.fromstring(data)
                code = root.findtext('Code') if root.tag == 'Error' else None
            except ET.ParseError:
                code = None
            # Share absence/auth errors/unstructured proxy 404 never mean missing receipt.
            if missing and relative and code in ('ResourceNotFound', 'ParentNotFound'):
                return None
            safe = {'httpStatus': 404, 'endpointKind': endpoint_kind(url)}
            if code in ERROR_CODES:
                safe['azureCode'] = code
            raise TransportError('FILE_ABSENCE_NOT_VERIFIED', safe)
        return data

    def capability(self):
        self.get(query={"restype": "share"})

    def read(self, run, execution):
        return self.get(f"rehearsal/{run}/receipts/{execution}.json", missing=True)

    def names(self, run, allow_missing=False):
        data = self.get(f"rehearsal/{run}/receipts", {"restype": "directory", "comp": "list"}, missing=allow_missing)
        if data is None:
            return None
        root = ET.fromstring(data)
        if root.findtext("NextMarker") or root.findall("./Entries/Directory"):
            raise TransportError("RECEIPT_DIRECTORY_UNEXPECTED")
        return {node.text for node in root.findall("./Entries/File/Name")}
