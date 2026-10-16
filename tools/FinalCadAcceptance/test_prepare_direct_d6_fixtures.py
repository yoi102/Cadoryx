"""Original source/matrix identity only. No old file access or native execution."""
import copy
import unittest

from prepare_direct_candidate import ROOT, read
from prepare_direct_d6_fixtures import HISTORY, MATRIX, ORIGINAL_PINS, check_matrix, check_original_sources


class OriginalD6RecoveryTests(unittest.TestCase):
    def inputs(self):
        return read(ROOT/HISTORY), {name: (ROOT/'capability-evidence/diagnostics/d6-finite-newbody'/name).read_bytes() for name in ORIGINAL_PINS}

    def test_actual_retained_writer_and_project_match_original_byte_pins(self):
        proof, sources = self.inputs(); check_original_sources(proof, sources)

    def test_changed_source_cannot_be_accepted_by_repinned_metadata(self):
        proof, sources = self.inputs(); sources['FixtureWriter.cs'] += b' '
        with self.assertRaisesRegex(ValueError, 'bytes differ'):
            check_original_sources(proof, sources)
        proof['source'][0]['sha256'] = '0'*64
        with self.assertRaisesRegex(ValueError, 'pins differ'):
            check_original_sources(proof, sources)

    def test_missing_extra_or_duplicate_writer_component_rejects(self):
        proof, sources = self.inputs()
        for invalid in ({'FixtureWriter.cs': sources['FixtureWriter.cs']}, dict(sources, extra=b'foreign')):
            with self.assertRaisesRegex(ValueError, 'bytes differ'):
                check_original_sources(proof, invalid)
        proof['source'].append(proof['source'][0])
        with self.assertRaisesRegex(ValueError, 'pins differ'):
            check_original_sources(proof, sources)

    def test_legacy_source_path_text_is_not_a_filesystem_input(self):
        proof, sources = self.inputs()
        for row in proof['source']:
            name=row['path'].replace('\\','/').split('/')[-1]
            row['path']='Z:/never-access-old-artifacts/nonexistent/'+name
        check_original_sources(proof, sources)

    def test_actual_ordered_original36_matrix_is_preserved(self):
        check_matrix(read(ROOT/MATRIX)['matrix'])

    def test_missing_or_duplicate_case_cannot_keep_the_original_matrix(self):
        original=read(ROOT/MATRIX)['matrix']
        for invalid in (original[:-1], original[:-1]+[original[0]]):
            with self.assertRaisesRegex(ValueError, 'ordered36'):
                check_matrix(invalid)

    def test_route_swap_with_identical_counts_and_case_reorder_reject(self):
        original=read(ROOT/MATRIX)['matrix']; changed=copy.deepcopy(original)
        changed[0]['route'],changed[2]['route']=changed[2]['route'],changed[0]['route']
        for invalid in (changed, list(reversed(original))):
            with self.assertRaisesRegex(ValueError, 'ordered36'):
                check_matrix(invalid)

    def test_changed_fixture_hash_cannot_silently_rebind_original_case(self):
        changed=copy.deepcopy(read(ROOT/MATRIX)['matrix']);changed[0]['fixture']['sha256']='0'*64
        with self.assertRaisesRegex(ValueError, 'ordered36'):
            check_matrix(changed)


if __name__ == '__main__':
    unittest.main(verbosity=2)
