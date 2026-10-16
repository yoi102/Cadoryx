"""Original UI assertion/provenance and pre-resolution containment tests only."""
from pathlib import Path
import json
import tempfile
import unittest

from prepare_direct_candidate import ROOT
from prepare_direct_material_ui import ORIGINAL,THEMES,assertions,project
from audit_direct_material_ui import STAGES,preflight_markers


class MaterialUiSourceTests(unittest.TestCase):
    def original(self):return (ROOT/ORIGINAL).read_bytes()

    def test_all71_assertions_survive_metadata_only_projection(self):
        text=project(self.original(),ROOT/'tools/FinalCadAcceptance/direct_material_ui_context.py')
        self.assertEqual(assertions(self.original().decode('utf-8-sig')),assertions(text))
        self.assertEqual(71,len(assertions(text)))
        self.assertNotIn("ROOT/f'artifacts/",text)
        self.assertNotIn("ROOT/'artifacts/",text)
        self.assertIn('noop == edited',text)
        self.assertIn("saved_path=directory/'actual-ui-material-1.cadoryx'",text)

    def test_weakened_original_assertion_cannot_be_reprojected(self):
        with self.assertRaisesRegex(ValueError,'original|Original'):
            project(self.original().replace(b'len(manifest[\'sections\'])==19',b'len(manifest[\'sections\'])>=1'),Path('adapter.py'))

    def test_original_six_theme_order_and_all_workflow_markers_retained(self):
        self.assertEqual([(2052,True),(2052,False),(1033,False),(1033,True),(1041,True),(1041,False)],[(r['culture'],r['dark']) for r in THEMES])
        self.assertEqual(37,len(set(STAGES)));self.assertIn('24b',STAGES);self.assertIn('39b',STAGES)

    def fixture(self,directory):
        output=directory/'output';output.mkdir()
        observation=output/'observation-0001.json'
        observation.write_text(json.dumps(dict(observation=dict(pid=531))),encoding='utf-8')
        for prefix in STAGES:
            (output/('sky-'+prefix+'-actual.json')).write_text(json.dumps(dict(stage=prefix,observationPath=str(observation))),encoding='utf-8')
        for name in ('observer-ready.json','observer-closed.json'):
            (output/name).write_text(json.dumps(dict(pid=531)),encoding='utf-8')
        return output

    def test_unchanged_checkpoint_may_reuse_the_same_actual_observation(self):
        with tempfile.TemporaryDirectory() as tmp:
            output=self.fixture(Path(tmp));self.assertEqual(37,len(preflight_markers(output,531)))

    def test_foreign_observation_is_rejected_before_any_read_or_resolve(self):
        with tempfile.TemporaryDirectory() as tmp:
            output=self.fixture(Path(tmp));marker=output/'sky-03-actual.json';value=json.loads(marker.read_text(encoding='utf-8'))
            value['observationPath']=str(Path(tmp)/'never-read'/'observation-9999.json');marker.write_text(json.dumps(value),encoding='utf-8')
            with self.assertRaisesRegex(ValueError,'escaped'):preflight_markers(output,531)

    def test_missing_original_stage_or_duplicate_marker_cannot_pass(self):
        with tempfile.TemporaryDirectory() as tmp:
            output=self.fixture(Path(tmp));(output/'sky-39b-actual.json').rename(output/'unused.json')
            with self.assertRaisesRegex(ValueError,'missing or duplicated'):preflight_markers(output,531)
        with tempfile.TemporaryDirectory() as tmp:
            output=self.fixture(Path(tmp));(output/'sky-03-duplicate.json').write_bytes((output/'sky-03-actual.json').read_bytes())
            with self.assertRaisesRegex(ValueError,'missing or duplicated'):preflight_markers(output,531)

    def test_foreign_process_and_observer_failures_reject_acceptance(self):
        with tempfile.TemporaryDirectory() as tmp:
            output=self.fixture(Path(tmp))
            with self.assertRaisesRegex(ValueError,'another process'):preflight_markers(output,532)
            (output/'observer-failure.json').write_text('{}',encoding='utf-8')
            with self.assertRaisesRegex(ValueError,'observer failed'):preflight_markers(output,531)


if __name__=='__main__':unittest.main(verbosity=2)
