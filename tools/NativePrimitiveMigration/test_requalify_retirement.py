import os
from pathlib import Path
import tempfile
import unittest

import requalify_retirement as r


class RetirementReceptionGuards(unittest.TestCase):
    def setUp(self):
        self.root=Path(tempfile.mkdtemp(prefix='fixture-',dir=os.environ['CADORYX_PRIMITIVE_RETIREMENT_FIXTURE_ROOT']))

    def test_exact_reference_passes_and_changed_payload_rejects(self):
        file=self.root/'input.json';file.write_bytes(b'exact input')
        row=r.ref(file);self.assertEqual(r.pin(row),file)
        file.write_bytes(b'changed input')
        with self.assertRaisesRegex(ValueError,'Pinned input changed'):r.pin(row)

    def test_new_owned_physical_output_is_allowed(self):
        r.physical(self.root/'new-output',True)

    def test_existing_attempt_is_preserved(self):
        with self.assertRaisesRegex(ValueError,'Preserve existing'):r.physical(self.root,True)

    def test_c_fallback_foreign_sdk_and_parent_escape_reject(self):
        for path in ('C:/temp/retirement','G:/proCache/OcctSharp/new/output','G:/proCache/Cadoryx/persistent/../escape'):
            with self.assertRaises(ValueError):r.physical(Path(path),True)


if __name__=='__main__':unittest.main()
