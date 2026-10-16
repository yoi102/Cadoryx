"""Tiny metadata/ZIP tamper fixtures only. No CAD generation or native loads."""
import copy
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from prepare_direct_candidate import ROOT, read
from prepare_direct_d6_fixtures import HISTORY
from audit_direct_d6_fixtures import check_archive, check_rows


class D6FixtureAuditTests(unittest.TestCase):
    def result(self):
        history = read(ROOT/HISTORY)
        return history, dict(state='SIX_EXACT_D6_WINDOW_FIXTURES_CREATED_REOPENED_PENDING_INDEPENDENT_AUDIT',
            rows=[copy.deepcopy(row['fixture']) for row in history['archives']], assetsRemaining=0,
            desktopInputStarted=False, actualWpfWindowAcceptance=False, performanceAcceptance=False, productionApplied=False)

    def test_all_six_original_intents_and_checks_are_required(self):
        history, result = self.result(); self.assertEqual(6, len(check_rows(result, history)))

    def test_partial_or_duplicated_fixture_cannot_fill_the_original_six(self):
        history, result = self.result()
        for rows in (result['rows'][:-1], result['rows'][:-1]+[result['rows'][0]]):
            changed=copy.deepcopy(result);changed['rows']=rows
            with self.assertRaisesRegex(ValueError, 'six distinct'):
                check_rows(changed, history)

    def test_same_labels_with_different_geometry_intent_or_expected_volume_reject(self):
        history, result = self.result()
        for field,value in (('kind','cylinder'),('negative',True),('side','Negative'),('branch','Far'),('capability','other'),('expectedVolumeMm3',95)):
            changed=copy.deepcopy(result);changed['rows'][0][field]=value
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, 'intent/analytic volume'):
                check_rows(changed, history)
        changed=copy.deepcopy(result);changed['rows'][0]['frame']['Translation']['Z']=5
        with self.assertRaisesRegex(ValueError, 'intent/analytic volume'):
            check_rows(changed, history)

    def test_native_reopen_and_unconsumed_source_checks_cannot_be_omitted(self):
        history, result = self.result()
        for field in ('originalBodiesPreserved','seedAssetNotAuthored','savedReopened'):
            changed=copy.deepcopy(result);changed['rows'][0][field]=False
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, 'checks incomplete'):
                check_rows(changed, history)

    def test_asset_leak_fake_zero_or_window_claim_cannot_be_generation_pass(self):
        history, result = self.result()
        for field,value in (('assetsRemaining',1),('assetsRemaining',False),('desktopInputStarted',True),('actualWpfWindowAcceptance',True)):
            changed=copy.deepcopy(result);changed[field]=value
            with self.subTest(field=field,value=value), self.assertRaisesRegex(ValueError, 'outcome differs'):
                check_rows(changed, history)

    def archive(self, *, corrupt=False, duplicate=False, document='current'):
        folder=Path(tempfile.mkdtemp(prefix='cadoryx-d6-zip-audit-')); file=folder/'fixture.cadoryx'
        data=b'fixture section metadata only'
        manifest=dict(documentId={'value':document},requiredCapabilities=['cadoryx.finite-surface-new-body.1'],
            sections=[dict(path='document.json',length=len(data),sha256=hashlib.sha256(data).hexdigest())])
        if duplicate: manifest['sections']*=2
        with zipfile.ZipFile(file,'w') as z:
            z.writestr('manifest.json',json.dumps(manifest));z.writestr('document.json',b'changed' if corrupt else data)
        return file, dict(sha256=hashlib.sha256(file.read_bytes()).hexdigest().upper(),documentId={'Value':'current'})

    def test_new_archive_hash_document_and_sections_are_checked_independently(self):
        file,row=self.archive();check_archive(file,row)
        row['sha256']='0'*64
        with self.assertRaisesRegex(ValueError, 'bytes changed'):
            check_archive(file,row)
        for options,reason in ((dict(corrupt=True),'length/hash'),(dict(duplicate=True),'Unique complete'),(dict(document='foreign'),'document/capability')):
            file,row=self.archive(**options)
            with self.subTest(options=options), self.assertRaisesRegex(ValueError,reason):
                check_archive(file,row)


if __name__ == '__main__':
    unittest.main(verbosity=2)
