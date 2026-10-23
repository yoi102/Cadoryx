from pathlib import Path
import tempfile
import unittest
from wait_delivery import unstarted


class UnstartedAdmission(unittest.TestCase):
    def test_received_packages_without_scope_are_admissible(self):
        with tempfile.TemporaryDirectory() as name:
            root=Path(name);(root/'reception.json').write_text('{}');unstarted(root)

    def test_scope_partial_prepare_and_prior_delivery_are_never_overwritten(self):
        for name in ('resource-scope.json','runner-inputs','delivery1'):
            with self.subTest(name=name),tempfile.TemporaryDirectory() as folder:
                root=Path(folder);path=root/name
                if path.suffix:path.write_text('preserve')
                else:path.mkdir()
                with self.assertRaises(AssertionError):unstarted(root)
                self.assertTrue(path.exists())


if __name__=='__main__':unittest.main()
