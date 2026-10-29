"""Guard full-suite scope and result completeness without native execution."""
from collections import Counter
from pathlib import Path
import tempfile
import os
import unittest
import run

class ScopeTests(unittest.TestCase):
    def setUp(self):self.deferred=[f'case{i}' for i in range(24)]
    def test_only_exact_deferred_cases_removed_and_new_cases_retained(self):
        original=self.deferred+['old','old'];current=original+['new']
        self.assertEqual(Counter(old=2,new=1),run.expected_cases(current,self.deferred,original))
    def test_missing_or_ambiguous_deferral_rejected(self):
        for names in (self.deferred[:-1]+['old'],self.deferred+['case0','old']):
            with self.assertRaises(AssertionError):run.expected_cases(names,self.deferred,self.deferred+['old'])
    def test_original_multiplicity_cannot_be_replaced_with_new_tests(self):
        with self.assertRaises(AssertionError):run.expected_cases(self.deferred+['old','new'],self.deferred,self.deferred+['old','old'])
    def test_deferral_scope_cannot_expand_or_collapse_to_method(self):
        for names in (self.deferred+['extra'],['method']):
            with self.assertRaises(AssertionError):run.expected_cases(self.deferred,names,self.deferred)
    def test_display_filter_escapes_operator_characters(self):
        self.assertEqual(r'DisplayName!=x\(a: "q"\)\&y\|z',run.test_filter(['x(a: "q")&y|z']))
        self.assertEqual(r'DisplayName!=a\\b',run.test_filter([r'a\b']))
    def test_empty_or_partial_trx_is_rejected(self):
        folder=Path(tempfile.mkdtemp(dir=os.environ['FULLAPP_REGRESSION_FIXTURE_ROOT']))
        path=folder/'partial.trx';path.write_text('<TestRun><Results/></TestRun>')
        with self.assertRaises(AssertionError):run.audit_results(path,Counter(old=1))

if __name__=='__main__':unittest.main(verbosity=2)
