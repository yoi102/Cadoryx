"""Small evidence-tamper fixtures; no compiler, native, provider or old cache access."""
from pathlib import Path
import tempfile
import unittest
import xml.etree.ElementTree as ET

from audit_feedback_focused import audit_focused_trx


class FocusedEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.folder = Path(tempfile.mkdtemp(prefix="cadoryx-feedback-audit-"))
        self.names = ["Cadoryx.Tests.First.Case(value: 1)", "Cadoryx.Tests.Second.Case"]

    def trx(self, *, names=None, outcome="Passed", duplicate=False, total=2, summary="Completed"):
        ns = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
        root = ET.Element(ns + "TestRun")
        results = ET.SubElement(root, ns + "Results")
        for index, name in enumerate(self.names if names is None else names):
            ET.SubElement(results, ns + "UnitTestResult", testName=name, testId=str(0 if duplicate else index), outcome=outcome)
        terminal = ET.SubElement(root, ns + "ResultSummary", outcome=summary)
        ET.SubElement(terminal, ns + "Counters", total=str(total), executed="2", passed="2", failed="0", notExecuted="0", error="0", aborted="0")
        file = self.folder / "runtime.trx"
        ET.ElementTree(root).write(file, encoding="utf-8", xml_declaration=True)
        return file

    def test_exact_actual_names_pass(self):
        self.assertEqual(2, audit_focused_trx(self.trx(), self.names))

    def test_replacement_case_with_same_count_rejects(self):
        with self.assertRaisesRegex(ValueError, "multiplicities"):
            audit_focused_trx(self.trx(names=[self.names[0], "Foreign"]), self.names)

    def test_duplicate_result_cannot_replace_another(self):
        with self.assertRaisesRegex(ValueError, "multiplicities"):
            audit_focused_trx(self.trx(names=[self.names[0]] * 2), self.names)

    def test_truncated_parameter_names_keep_multiplicities_and_distinct_ids(self):
        repeated = [self.names[0]] * 2
        self.assertEqual(2, audit_focused_trx(self.trx(names=repeated), repeated))
        with self.assertRaisesRegex(ValueError, "identities"):
            audit_focused_trx(self.trx(names=repeated, duplicate=True), repeated)

    def test_duplicate_identity_rejects(self):
        with self.assertRaisesRegex(ValueError, "identities"):
            audit_focused_trx(self.trx(duplicate=True), self.names)

    def test_skipped_or_failed_result_rejects(self):
        for outcome in ("Failed", "NotExecuted"):
            with self.subTest(outcome=outcome), self.assertRaisesRegex(ValueError, "failed or skipped"):
                audit_focused_trx(self.trx(outcome=outcome), self.names)

    def test_counters_and_nonterminal_outcome_reject(self):
        with self.assertRaisesRegex(ValueError, "counters"):
            audit_focused_trx(self.trx(total=3), self.names)
        with self.assertRaisesRegex(ValueError, "not terminal"):
            audit_focused_trx(self.trx(summary="InProgress"), self.names)


if __name__ == "__main__":
    unittest.main(verbosity=2)
