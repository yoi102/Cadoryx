"""Small From36 matrix mutation checks; no compiler, native or window work."""
import copy
from itertools import product
import unittest

from prepare_direct_from_host import check_matrix


class FromMatrixTests(unittest.TestCase):
    def record(self):
        fixtures = [dict(surface=s, fixture=dict(path=s + '.cadoryx', sha256='fixture'), extendedControls=e)
                    for s, e in (('Bezier', 'PASS'), ('BSpline', 'NOT RUN'))]
        return dict(state='ADDITIONAL_FROM_WINDOW36_SOURCE_PREPARED_NOT_COMPILED_NOT_RUN',
            directPhysical=True, oldArtifactsAccessed=False, originalD6MatrixUnchanged=True,
            observerInjectsInput=False, nativeReplayUndoRedoPersistenceAssetsAndBindingChecksRetained=True,
            readinessSeconds=30, deadlineSeconds=300, expectedVolumeMm3=80, toleranceMm3=1e-5,
            compiled=False, windowRun=False, AFComplete=False, fixtures=fixtures,
            matrix=[dict(surface=f['surface'], fixture=f['fixture'], language=l, route=r, phase=p)
                    for f,l,r,p in product(fixtures, ('en-US','zh-CN','ja-JP'),
                                          ('confirm','cancel','close'), ('create','edit'))])

    def test_original_ordered36_is_accepted(self):
        check_matrix(self.record())

    def test_same_count_duplicate_reordered_or_wrong_route_rejects(self):
        base = self.record()
        for transform in ('duplicate','reorder','route','partial','fixture'):
            row = copy.deepcopy(base)
            if transform == 'duplicate': row['matrix'][1] = copy.deepcopy(row['matrix'][0])
            elif transform == 'reorder': row['matrix'][0],row['matrix'][1] = row['matrix'][1],row['matrix'][0]
            elif transform == 'route': row['matrix'][0]['route'] = 'cancel'
            elif transform == 'partial': row['matrix'].pop()
            else: row['matrix'][0]['fixture'] = dict(path='foreign.cadoryx',sha256='fixture')
            with self.subTest(transform=transform), self.assertRaisesRegex(ValueError,'ordered From36'):
                check_matrix(row)

    def test_bspline_unexecuted_extended_controls_cannot_be_promoted(self):
        row = self.record(); row['fixtures'][1]['extendedControls'] = 'PASS'
        with self.assertRaisesRegex(ValueError,'extended controls'):
            check_matrix(row)

    def test_budgets_assertions_and_actual_ui_status_cannot_be_relaxed(self):
        for key,value in (('deadlineSeconds',301),('readinessSeconds',31),('toleranceMm3',1e-4),
                          ('expectedVolumeMm3',79),('compiled',True),('windowRun',True),
                          ('AFComplete',True),('observerInjectsInput',True),('oldArtifactsAccessed',True),
                          ('nativeReplayUndoRedoPersistenceAssetsAndBindingChecksRetained',False)):
            row = self.record(); row[key] = value
            with self.subTest(key=key), self.assertRaisesRegex(ValueError,'contract'):
                check_matrix(row)


if __name__ == '__main__':
    unittest.main(verbosity=2)
