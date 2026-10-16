"""Original assertion projection and path guards only; no runtime or UI work."""
import ast
from pathlib import Path
import unittest

from prepare_direct_candidate import ROOT
from prepare_direct_recovery import AUDITORS, MAIN_MATRIX, assertion_trees, project
from audit_direct_recovery import preflight_result_paths


class RecoveryProjectionTests(unittest.TestCase):
    def test_every_original_assertion_remains_ast_identical(self):
        for name in AUDITORS.values():
            original = (ROOT / 'tools/CurrentCadCandidate' / name).read_text(encoding='utf-8-sig')
            projected = project(original, ROOT / 'tools/FinalCadAcceptance/direct_recovery_context.py')
            self.assertEqual(assertion_trees(original), assertion_trees(projected))
            self.assertGreater(len(assertion_trees(projected)), 20)
            self.assertIn('Path(current.AUDIT_OUTPUT)', projected)
            self.assertNotIn("Path(__file__).with_name('recovery-current.py')", projected)
            self.assertNotIn('artifacts/', projected)
            ast.parse(projected)

    def test_missing_or_duplicate_metadata_anchors_reject(self):
        original = (ROOT / 'tools/CurrentCadCandidate/audit-recovery24.py').read_text(encoding='utf-8-sig')
        needle = "Path(__file__).with_name('recovery-current.py')"
        for text in (original.replace(needle,'Path("wrong")'),original+'\n'+needle,
                     original.replace("output = draft / (runtime + '-verification.json')",'output = Path("wrong")')):
            with self.assertRaisesRegex(ValueError,'anchor'):
                project(text, Path('never-read.py'))

    def test_original_main36_axes_are_not_replaced_by_d6_or_from36(self):
        from itertools import product
        m=MAIN_MATRIX
        self.assertEqual(36,len(list(product(m['cultures'],m['nativeLosses'],m['routes'],m['failedActivePane']))))
        self.assertEqual(['en-US','zh-CN','ja-JP'],m['cultures'])
        self.assertEqual(['recover','detach-before-dispatch','cleanup-callback-fails'],m['routes'])
        self.assertEqual([0,1],m['failedActivePane'])


class RecoveryPathPreflightTests(unittest.TestCase):
    def fixture(self):
        output=ROOT/'.local/evidence/not-a-real-runtime/recovery24/runtime-1'
        candidate=Path('G:/proCache/Cadoryx/runs/not-a-real-runtime/build/hosts')
        sdk=dict(native={'Fixture.dll':'test-hash'})
        result=dict(cases=[dict(name='case-1',images=[dict(path=str(output/'case-1/before.png'))])],
                    native=[dict(name='Fixture.dll',path=str(candidate/'occt/Fixture.dll'),sha256='test-hash')])
        return result,output,candidate,sdk

    def test_owned_paths_pass_without_reading_or_resolving_any_file(self):
        preflight_result_paths(*self.fixture())

    def test_foreign_or_parent_escaping_image_and_case_names_reject_before_io(self):
        for fault in ('foreign','parent','case-parent','case-slash','case-colon'):
            result,output,candidate,sdk=self.fixture()
            if fault=='foreign':result['cases'][0]['images'][0]['path']=str(ROOT/'artifacts/never-read.png')
            elif fault=='parent':result['cases'][0]['images'][0]['path']=str(output/'../never-read.png')
            elif fault=='case-parent':result['cases'][0]['name']='..'
            elif fault=='case-slash':result['cases'][0]['name']='../escape'
            else:result['cases'][0]['name']='C:escape'
            with self.subTest(fault=fault),self.assertRaisesRegex(ValueError,'escaped'):
                preflight_result_paths(result,output,candidate,sdk)

    def test_native_record_cannot_resolve_a_foreign_folder_or_relabel_its_bytes(self):
        for key,value in (('path',str(ROOT/'artifacts/never-read.dll')),('name','Foreign.dll'),('sha256','changed')):
            result,output,candidate,sdk=self.fixture();result['native'][0][key]=value
            with self.subTest(key=key),self.assertRaisesRegex(ValueError,'native record'):
                preflight_result_paths(result,output,candidate,sdk)


if __name__=='__main__':
    unittest.main(verbosity=2)
