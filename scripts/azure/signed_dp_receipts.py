"""Strict signed synthetic receipt v1. No Azure calls or secret persistence."""
import base64
import hashlib
import json
import re
from cryptography.exceptions import InvalidSignature
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec, utils


class ReceiptError(RuntimeError):
    pass


def need(ok, category):
    if not ok:
        raise ReceiptError(category)


def canonical(value):
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=True).encode("ascii")


def _pairs(items):
    result = {}
    for key, value in items:
        need(key not in result, "DUPLICATE_JSON_FIELD")
        result[key] = value
    return result


def parse(data):
    need(isinstance(data, bytes) and 0 < len(data) <= 65536, "RECEIPT_SIZE_INVALID")
    try:
        return json.loads(data.decode("utf-8"), object_pairs_hook=_pairs,
                          parse_constant=lambda _: (_ for _ in ()).throw(ReceiptError("JSON_CONSTANT_INVALID")))
    except (ValueError, UnicodeError):
        raise ReceiptError("RECEIPT_PARTIAL_OR_INVALID") from None


def new_key():
    private = ec.generate_private_key(ec.SECP256R1())
    public = base64.b64encode(private.public_key().public_bytes(serialization.Encoding.DER,
                                serialization.PublicFormat.SubjectPublicKeyInfo)).decode("ascii")
    return private, public


def private_value(key):
    return base64.b64encode(key.private_bytes(serialization.Encoding.DER, serialization.PrivateFormat.PKCS8,
                                             serialization.NoEncryption())).decode("ascii")


def checks(phase, azure=True):
    return dict(cifs=azure, uidGid1654=azure, privateModes=azure, noSymlinks=True,
                readWriteCreateFlushReadback=True, keyMembership=True, gitHubUnprotect=True,
                assessorUnprotect=True, wrongPurposeRejected=True, wrongApplicationRejected=True,
                seedReceiptVerified=phase == "verify", persistedManifestVerified=phase == "verify")


def verify(data, public, expected, seen=None, allow_fixture=False):
    envelope = parse(data)
    need(isinstance(envelope, dict) and set(envelope) == {"algorithm", "payload", "signature"}, "ENVELOPE_FIELDS_INVALID")
    need(envelope["algorithm"] == "ES256-P1363", "ALGORITHM_INVALID")
    p = envelope["payload"]
    fields = {"schemaVersion", "runId", "phase", "challenge", "executionId", "processInstanceId", "imageDigest",
              "artifactManifestDigest", "seedReceiptDigest", "runtime", "checks"}
    need(isinstance(p, dict) and set(p) == fields, "PAYLOAD_FIELDS_INVALID")
    need(type(p["schemaVersion"]) is int and p["schemaVersion"] == 1, "SCHEMA_UNSUPPORTED")
    for field in fields - {"schemaVersion", "checks"}:
        need(isinstance(p[field], str), "PAYLOAD_TYPE_INVALID")
    for field, length in (("runId", 32), ("challenge", 64), ("processInstanceId", 32), ("artifactManifestDigest", 64)):
        need(re.fullmatch("[a-f0-9]{" + str(length) + "}", p[field]) is not None, "PAYLOAD_FORMAT_INVALID")
    need(p["phase"] in ("seed", "verify"), "PHASE_INVALID")
    need(re.fullmatch(r"uninet-dp-rehearsal-[a-z0-9-]{1,80}", p["executionId"]) is not None, "EXECUTION_FORMAT_INVALID")
    need(re.fullmatch(r"docker\.io/trangtanduoc/uninet-dp-rehearsal@sha256:[a-f0-9]{64}", p["imageDigest"]) is not None, "IMAGE_FORMAT_INVALID")
    need(p["seedReceiptDigest"] == "" if p["phase"] == "seed" else re.fullmatch("[a-f0-9]{64}", p["seedReceiptDigest"]) is not None,
         "SEED_CHAIN_INVALID")
    runtime = "windows-fixture" if allow_fixture else "azure-linux-cifs"
    need(p["runtime"] == runtime and isinstance(p["checks"], dict)
         and set(p["checks"]) == set(checks(p["phase"])), "RUNTIME_OR_CHECKS_INVALID")
    need(all(type(v) is bool for v in p["checks"].values()) and p["checks"] == checks(p["phase"], not allow_fixture), "REQUIRED_CHECK_FAILED")
    for field in ("runId", "phase", "challenge", "executionId", "imageDigest", "seedReceiptDigest"):
        need(field in expected and p[field] == expected[field], "EXPECTED_CONTEXT_MISMATCH")
    try:
        key = serialization.load_der_public_key(base64.b64decode(public, validate=True))
        need(isinstance(key, ec.EllipticCurvePublicKey) and isinstance(key.curve, ec.SECP256R1), "KEY_CURVE_INVALID")
        sig = base64.b64decode(envelope["signature"], validate=True)
        need(len(sig) == 64, "SIGNATURE_LENGTH_INVALID")
        der = utils.encode_dss_signature(int.from_bytes(sig[:32], "big"), int.from_bytes(sig[32:], "big"))
        key.verify(der, canonical(p), ec.ECDSA(hashes.SHA256()))
    except InvalidSignature:
        raise ReceiptError("SIGNATURE_INVALID") from None
    except (ValueError, TypeError):
        raise ReceiptError("SIGNATURE_OR_KEY_INVALID") from None
    token = (p["runId"], p["phase"], p["executionId"])
    if seen is not None:
        need(token not in seen, "DUPLICATE_RECEIPT")
        seen.add(token)
    return p, hashlib.sha256(data).hexdigest()
