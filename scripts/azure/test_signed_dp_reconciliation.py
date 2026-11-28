"""Offline rejected-PUT and pre-execution reconciliation fixtures; no Azure calls."""
import base64
import copy
import io
import json
import tempfile
import unittest
import urllib.error
from pathlib import Path
from unittest.mock import Mock, patch

import test_signed_dp_rehearsal as existing
from test_signed_dp_rehearsal import c, module
import signed_dp_transport as t

reconciler = module('cloud-shell-reconcile-signed-dp.py', 'readonly_signed_reconciliation')


class ReconciliationTests(unittest.TestCase):
    def test_actual_azure_mount_options_rejection_is_retained_without_message(self):
        body = json.dumps({'error': {'code': 'ContainerAppVolumeMountOptionsNotSupported',
            'message': 'PRIVATE_SYNTHETIC_VALUE must never be printed',
            'target': 'properties.template.volumes[0].mountOptions'}}).encode()
        safe = t.safe_azure_error(body)
        self.assertEqual(safe.get('azureCode'), 'ContainerAppVolumeMountOptionsNotSupported')
        self.assertEqual(safe.get('field'), 'properties.template.volumes[0].mountOptions')
        self.assertNotIn('PRIVATE', json.dumps(safe))

    def controller(self):
        obj = existing.ControllerSafetyTests().make_controller()
        obj.files = Mock()
        obj.preflight = Mock()
        obj.state['operations'] = [{'operation': 'CONFIGURE_SEED', 'outcome': 'INTENT_RECONCILE_IF_INTERRUPTED'}]
        return obj

    def test_inspect_absent_job_no_execution_ids_preserves_journal(self):
        obj = self.controller()
        obj.arm.call.return_value = None
        obj.files.names.return_value = None
        with tempfile.TemporaryDirectory() as tmp:
            journal = Path(tmp) / 'journal.json'
            journal.write_text(json.dumps(obj.state))
            original = journal.read_bytes()
            with patch.object(c, 'JOURNAL', journal):
                obj.inspect(True)
            self.assertEqual(journal.read_bytes(), original)
        obj.files.names.assert_called_once_with(obj.state['runId'], allow_missing=True)
        self.assertEqual(obj.stage, 'INSPECT_PRE_EXECUTION_RECEIPT_DIRECTORY')
        self.assertTrue(all(call.args[0] == 'GET' for call in obj.arm.call.call_args_list))

    def test_unknown_intent_cannot_allow_missing_namespace(self):
        obj = self.controller()
        obj.state['operations'][0]['operation'] = 'START_SEED'
        obj.arm.call.return_value = None
        with self.assertRaisesRegex(RuntimeError, 'PRE_EXECUTION_STATE_NOT_VERIFIED'):
            obj.pre_execution_absence()
        obj.files.names.assert_not_called()

    def test_seed_id_blocks_pre_execution_absence(self):
        obj = self.controller()
        obj.state['phases']['seed']['executionId'] = 'uninet-dp-rehearsal-a'
        with self.assertRaisesRegex(RuntimeError, 'PRE_EXECUTION_STATE_NOT_VERIFIED'):
            obj.pre_execution_absence()

    def test_existing_job_blocks_absence(self):
        obj = self.controller()
        obj.arm.call.return_value = {'id': c.JOB}
        with self.assertRaisesRegex(RuntimeError, 'JOB_EXISTS_RECONCILE_EXECUTIONS'):
            obj.pre_execution_absence()

    def test_legacy_deployment_blocks_absence(self):
        obj = self.controller()
        obj.arm.call.side_effect = [None, {'properties': {'provisioningState': 'Failed'}}]
        with self.assertRaisesRegex(RuntimeError, 'LEGACY_DEPLOYMENT_REQUIRES_RECONCILIATION'):
            obj.pre_execution_absence()

    def test_production_drift_blocks_reconciliation(self):
        obj = self.controller()
        obj.production.side_effect = RuntimeError('PRODUCTION_DRIFT')
        with self.assertRaisesRegex(RuntimeError, 'PRODUCTION_DRIFT'):
            obj.pre_execution_absence()
        obj.files.names.assert_not_called()

    def test_transport_unknown_does_not_prove_job_absence(self):
        obj = self.controller()
        obj.arm.call.side_effect = t.TransportError('TRANSPORT_UNCERTAIN')
        with self.assertRaises(t.TransportError):
            obj.pre_execution_absence()

    def test_rejected_put_records_only_safe_error_no_retry(self):
        obj = self.controller()
        error = t.TransportError('HTTP_REJECTED_400', {'httpStatus': 400, 'azureCode': 'InvalidParameterValue'})
        obj.arm.call.side_effect = error
        with self.assertRaises(t.TransportError):
            obj.mutation('CONFIGURE_SEED', 'PUT', c.JOB + c.API, {'secret': 'NEVER_PRINT'})
        self.assertEqual(obj.arm.call.call_count, 1)
        op = obj.state['operations'][-1]
        self.assertEqual(op['outcome'], 'HTTP_REJECTED_REQUIRES_RECONCILIATION')
        self.assertEqual(op['safeError']['httpStatus'], 400)
        self.assertNotIn('NEVER_PRINT', json.dumps(obj.state))

    def test_activity_error_sanitizer_never_echoes_message_or_unknown_target(self):
        error = {'error': {'code': 'InvalidParameterValue', 'target': 'properties.configuration.secrets',
                           'message': 'PRIVATE_KEY_NEVER_PRINT', 'details': [
                               {'code': 'SECRET_VALUE_NEVER_PRINT', 'target': 'PRIVATE_KEY_NEVER_PRINT'}]}}
        safe = t.safe_azure_error(json.dumps(error).encode())
        self.assertEqual(safe['azureCode'], 'InvalidParameterValue')
        self.assertEqual(safe['field'], 'properties.configuration.secrets')
        self.assertNotIn('NEVER_PRINT', json.dumps(safe))

    def test_http400_diagnostics_bounded_and_sanitized(self):
        body = json.dumps({'error': {'code': 'InvalidRequestContent', 'message': 'PRIVATE'}}).encode()
        error = urllib.error.HTTPError('https://management.azure.com/example', 400, 'bad', {}, io.BytesIO(body))
        opener = Mock()
        opener.open.side_effect = error
        with patch.object(t.urllib.request, 'build_opener', return_value=opener):
            with self.assertRaises(t.TransportError) as caught:
                t.request('PUT', 'https://management.azure.com/example', {})
        self.assertEqual(caught.exception.safe['azureCode'], 'InvalidRequestContent')
        self.assertNotIn('PRIVATE', str(caught.exception.safe))

    def test_activity_event_filters_exact_scope_and_operation(self):
        event = {'resourceId': c.JOB, 'operationName': {'value': 'Microsoft.App/jobs/write'},
                 'status': {'value': 'Failed'}, 'subStatus': {'value': 'BadRequest'},
                 'properties': {'statusMessage': json.dumps({'error': {'code': 'InvalidParameterValue',
                                              'message': 'PRIVATE_SIGNING_KEY'}})}}
        self.assertEqual(reconciler.safe_event(event)['safeError']['azureCode'], 'InvalidParameterValue')
        self.assertNotIn('PRIVATE', json.dumps(reconciler.safe_event(event)))
        other = copy.deepcopy(event)
        other['resourceId'] = c.JOB + '-other'
        self.assertIsNone(reconciler.safe_event(other))
        event['operationName']['value'] = 'Microsoft.App/jobs/start/action'
        self.assertEqual(reconciler.safe_event(event)['operation'], 'Microsoft.App/jobs/start/action')
        event['operationName']['value'] = 'Microsoft.App/containerApps/write'
        self.assertIsNone(reconciler.safe_event(event))

    def test_reconcile_never_calls_mutation_or_save(self):
        obj = self.controller()
        obj.arm.call.return_value = None
        obj.files.names.return_value = None
        obj.guard = Mock()
        obj.guard.az.return_value = []
        with tempfile.TemporaryDirectory() as tmp:
            journal = Path(tmp) / 'journal.json'
            journal.write_text(json.dumps(obj.state))
            original = journal.read_bytes()
            with patch.object(reconciler.c, 'JOURNAL', journal), patch.object(c, 'JOURNAL', journal), \
                    patch.object(reconciler.urllib.request, 'urlopen') as health:
                health.return_value.__enter__.return_value.status = 200
                with patch.object(obj, 'mutation') as mutation:
                    reconciler.reconcile(obj, '2026-11-27T00:00:00Z')
                    mutation.assert_not_called()
            self.assertEqual(original, journal.read_bytes())
        obj.save.assert_not_called()
        self.assertTrue(all(call.args[0] == 'GET' for call in obj.arm.call.call_args_list))

    def test_missing_post_seed_receipt_fails_inspect(self):
        obj = self.controller()
        obj.state['phases']['seed']['executionId'] = 'uninet-dp-rehearsal-a'
        obj.files.read.return_value = None
        obj.arm.call.return_value = {'id': c.JOB}
        obj.history = Mock(return_value=[])
        with tempfile.TemporaryDirectory() as tmp:
            journal = Path(tmp) / 'journal.json'
            journal.write_text(json.dumps(obj.state))
            with patch.object(c, 'JOURNAL', journal), self.assertRaisesRegex(RuntimeError, 'RECEIPT_MISSING'):
                obj.inspect(True)
        obj.files.names.assert_not_called()

    def test_permission_error_diagnostics_never_contain_raw_body(self):
        body = b'{"error":{"code":"AuthorizationFailed","message":"SECRET_DO_NOT_PRINT"}}'
        error = urllib.error.HTTPError('https://management.azure.com/example', 403, 'bad', {}, io.BytesIO(body))
        opener = Mock()
        opener.open.side_effect = error
        with patch.object(t.urllib.request, 'build_opener', return_value=opener):
            with self.assertRaises(t.TransportError) as caught:
                t.request('PUT', 'https://management.azure.com/example', {})
        self.assertEqual(caught.exception.safe['httpStatus'], 403)
        self.assertNotIn('SECRET', str(caught.exception.safe))

    def test_readonly_arm_refuses_put_start_and_any_other_post(self):
        arm = Mock()
        readonly = reconciler.ReadOnlyArm(arm)
        for method, path in [('PUT', c.JOB + c.API), ('POST', c.JOB + '/start' + c.API),
                             ('POST', c.ACCOUNT + '/regenerateKey?api-version=2023-05-01')]:
            with self.assertRaisesRegex(t.TransportError, 'RECONCILIATION_WRITE_FORBIDDEN'):
                readonly.call(method, path)
        arm.call.assert_not_called()
        readonly.call('GET', c.JOB + c.API, missing=True)
        readonly.call('POST', c.ACCOUNT + '/listKeys?api-version=2023-05-01')
        self.assertEqual(arm.call.call_count, 2)


class FileAbsenceTests(unittest.TestCase):
    def setUp(self):
        self.reader = t.ReceiptFiles(base64.b64encode(b'x' * 64).decode())
        self.run = 'a' * 32
        self.missing = b'<Error><Code>ResourceNotFound</Code><Message>withheld</Message></Error>'

    def test_namespace_absent_only_explicit_pre_execution_context(self):
        with patch.object(t, 'request', return_value=(404, self.missing)):
            self.assertIsNone(self.reader.names(self.run, allow_missing=True))
            with self.assertRaises(t.TransportError):
                self.reader.names(self.run)

    def test_share_not_found_is_never_namespace_absence(self):
        with patch.object(t, 'request', return_value=(404, b'<Error><Code>ShareNotFound</Code></Error>')):
            with self.assertRaises(t.TransportError):
                self.reader.names(self.run, allow_missing=True)

    def test_arbitrary404_is_rejected(self):
        for body in (b'', b'<html>404</html>', b'<Error><Code>AuthenticationFailed</Code></Error>'):
            with patch.object(t, 'request', return_value=(404, body)), self.assertRaises(t.TransportError):
                self.reader.read(self.run, 'uninet-dp-rehearsal-a')

    def test_expected_receipt_missing_is_not_pass(self):
        with patch.object(t, 'request', return_value=(404, self.missing)):
            self.assertIsNone(self.reader.read(self.run, 'uninet-dp-rehearsal-a'))
        # Caller must reject missing bytes; none is never a verified receipt.
        with self.assertRaises(c.receipts.ReceiptError):
            c.receipts.verify(b'', '', {})

    def test_valid_receipt_bytes_unchanged(self):
        with patch.object(t, 'request', return_value=(200, b'signed-fixture')):
            self.assertEqual(self.reader.read(self.run, 'uninet-dp-rehearsal-a'), b'signed-fixture')

    def test_auth_failure_not_namespace_absence(self):
        with patch.object(t, 'request', side_effect=t.TransportError('HTTP_REJECTED_403')):
            with self.assertRaises(t.TransportError):
                self.reader.names(self.run, allow_missing=True)


if __name__ == '__main__':
    unittest.main()
