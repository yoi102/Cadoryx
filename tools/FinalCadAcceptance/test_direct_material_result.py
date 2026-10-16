"""Metadata tamper cases only; synthetic inputs never qualify material runtime."""
from copy import deepcopy
from pathlib import Path
import unittest

from prepare_direct_candidate import ROOT, read
from audit_direct_material import check_result


class MaterialResultBoundaryTests(unittest.TestCase):
    def setUp(self):
        self.baseline = read(ROOT / 'tools/CadMaterialRendererProbe/original82-baseline.json')
        self.output = Path('G:/material-test/evidence'); self.candidate = Path('G:/material-test/candidate')
        self.expected = {kind:[dict(name=f'{kind}-{i}.dll',sha256=f'{i:064X}') for i in range(count)]
                         for kind,count in (('managed',30),('native',62))}
        self.result = dict(state='PASS',passed=82,planned=82,failed=0,
            results=[dict(name=n,status='PASS',error=None,assets=dict(Count=0,SizeBytes=0),milliseconds=0)
                     for n in self.baseline['expectedCaseNames']],
            frames=[dict(name=r['name'][4:-4],path=str(self.output / r['name']),width=480,height=320)
                    for r in self.baseline['frames']])
        for kind in ('managed','native'):
            self.result[kind] = [dict(r,path=str(self.candidate / ('occt' if kind == 'native' else '') / r['name']))
                                 for r in self.expected[kind]]

    def check(self, result=None):
        return check_result(result or self.result,self.baseline,self.expected,self.output,self.candidate)

    def test_exact_original_order_keeps_all_full_frame_paths(self):
        paths = self.check()
        self.assertEqual(346,len(paths)); self.assertEqual(346,len(set(paths)))

    def test_summary_pass_cannot_hide_failed_case_or_asset_leak(self):
        for key,value in (('status','FAIL'),('error','actual failure'),('assets',dict(Count=1,SizeBytes=4))):
            with self.subTest(key=key):
                result=deepcopy(self.result);result['results'][11][key]=value
                with self.assertRaisesRegex(ValueError,'failed or leaked'): self.check(result)

    def test_reordered_missing_or_duplicate_original_cases_fail(self):
        for fault in ('order','missing','duplicate'):
            result=deepcopy(self.result)
            if fault == 'order': result['results'].reverse()
            elif fault == 'missing': result['results'].pop()
            else: result['results'][1]=result['results'][0]
            with self.subTest(fault=fault), self.assertRaisesRegex(ValueError,'ordered82'): self.check(result)

    def test_thumbnail_or_foreign_frame_path_rejected_before_file_reads(self):
        for key,value in (('width',120),('height',80),('path','C:/outside/frame.png')):
            result=deepcopy(self.result);result['frames'][0][key]=value
            with self.subTest(key=key), self.assertRaisesRegex(ValueError,'escaped|dimensions'): self.check(result)

    def test_missing_or_reordered_full_frames_fail(self):
        for fault in ('missing','order','duplicate'):
            result=deepcopy(self.result)
            if fault == 'missing':result['frames'].pop()
            elif fault == 'order':result['frames'].reverse()
            else:result['frames'][1]=result['frames'][0]
            with self.subTest(fault=fault), self.assertRaisesRegex(ValueError,'ordered346'):self.check(result)

    def test_foreign_native_or_managed_origin_fails_before_read(self):
        for kind in ('managed','native'):
            result=deepcopy(self.result);result[kind][0]['path']='C:/foreign.dll'
            with self.subTest(kind=kind),self.assertRaisesRegex(ValueError,'path or hash'):self.check(result)

    def test_duplicate_loaded_identity_cannot_replace_required_module(self):
        for kind in ('managed','native'):
            result=deepcopy(self.result);result[kind][1]=result[kind][0]
            with self.subTest(kind=kind),self.assertRaisesRegex(ValueError,'inventory'):self.check(result)


if __name__ == '__main__':
    unittest.main(verbosity=2)
