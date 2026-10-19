import unittest
from prepare import ROOT, actual_test_class


class ActualPartialClassScope(unittest.TestCase):
    def test_real_boundary_source_maps_to_parent_not_filename(self):
        path=ROOT/'Cadoryx.Tests/FiniteSurfaceExtrusionBoundaryTests.cs'
        self.assertEqual(actual_test_class(path.read_text(encoding='utf-8-sig')),
                         'FiniteSurfaceExtrusionTests')

    def test_multiple_files_resolve_to_one_actual_partial_class(self):
        names={actual_test_class((ROOT/'Cadoryx.Tests'/name).read_text(encoding='utf-8-sig'))
               for name in ('PlanarFaceEditingBoundaryTests.cs','PlanarFaceEditingTests.cs')}
        self.assertEqual(names,{'PlanarFaceEditingTests'})

    def test_missing_public_test_class_is_rejected(self):
        with self.assertRaisesRegex(ValueError,'Actual public test class required'):
            actual_test_class('private sealed class Fixture {}')


if __name__=='__main__':unittest.main()
