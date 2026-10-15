"""Tiny evidence-tamper fixtures; no compilation, native loads or production cache access."""
from pathlib import Path
import hashlib
import tempfile
import unittest
import xml.etree.ElementTree as ET

from audit_direct_candidate import audit_payload, audit_trx


class DirectEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.folder = Path(tempfile.mkdtemp(prefix="cadoryx-direct-evidence-test-"))
        self.deferred = [f"deferred-{index}" for index in range(24)]
        self.passing = ['Cadoryx.Tests.Example(value: "& (x)")', "Cadoryx.Tests.Second"]

    def trx(self, *, names=None, outcome="Passed", duplicate_id=False, counter_delta=0):
        ns = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"
        root = ET.Element(ns + "TestRun")
        rows = ET.SubElement(root, ns + "Results")
        names = self.passing if names is None else names
        for index, name in enumerate(names):
            ET.SubElement(rows, ns + "UnitTestResult", testName=name, outcome=outcome,
                          testId=str(0 if duplicate_id else index))
        summary = ET.SubElement(root, ns + "ResultSummary", outcome="Completed")
        ET.SubElement(summary, ns + "Counters", total=str(len(names) + counter_delta), executed=str(len(names)),
                      passed=str(len(names)), failed="0", notExecuted="0", error="0", aborted="0")
        file = self.folder / "result.trx"
        ET.ElementTree(root).write(file, encoding="utf-8", xml_declaration=True)
        return file

    def test_exact_current_names_minus24_pass_and_xml_escaping_is_preserved(self):
        self.assertEqual(2, audit_trx(self.trx(), self.deferred + self.passing, self.deferred))

    def test_same_count_with_replaced_case_is_not_a_full_pass(self):
        with self.assertRaisesRegex(ValueError, "multiplicities"):
            audit_trx(self.trx(names=[self.passing[0], "foreign"]), self.deferred + self.passing, self.deferred)

    def test_duplicating_one_case_cannot_replace_another(self):
        with self.assertRaisesRegex(ValueError, "multiplicities"):
            audit_trx(self.trx(names=[self.passing[0]] * 2), self.deferred + self.passing, self.deferred)

    def test_duplicate_trx_test_identity_rejects(self):
        with self.assertRaisesRegex(ValueError, "identities"):
            audit_trx(self.trx(duplicate_id=True), self.deferred + self.passing, self.deferred)

    def test_skipped_or_incomplete_outcome_cannot_be_counted_as_pass(self):
        with self.assertRaisesRegex(ValueError, "must pass"):
            audit_trx(self.trx(outcome="NotExecuted"), self.deferred + self.passing, self.deferred)

    def test_forged_summary_counters_reject(self):
        with self.assertRaisesRegex(ValueError, "counters"):
            audit_trx(self.trx(counter_delta=1), self.deferred + self.passing, self.deferred)

    def test_executed_deferred_case_does_not_become_a_pass(self):
        with self.assertRaisesRegex(ValueError, "multiplicities"):
            audit_trx(self.trx(names=self.passing + self.deferred[:1]), self.deferred + self.passing, self.deferred)

    def payload(self):
        managed_names = ["OcctSharp.dll"] + [f"OcctSharp.Module{index}.dll" for index in range(12)]
        native_names = ["OcctSharp.Native.dll"] + [f"native-{index}.dll" for index in range(61)]
        native_dir = self.folder / "occt"
        native_dir.mkdir()
        managed, native = {}, {}
        for base, names, output in ((self.folder, managed_names, managed), (native_dir, native_names, native)):
            for name in names:
                content = ("owned fixture " + name).encode()
                (base / name).write_bytes(content)
                output[name] = hashlib.sha256(content).hexdigest().upper()
        observed = dict(observed=62, modules=[dict(name=name, path=str(native_dir / name), sha256=value)
                                             for name, value in native.items()])
        return managed, native, observed

    def test_complete_disk_and_observed_payload_match(self):
        managed, native, observed = self.payload()
        audit_payload(self.folder, managed, native, observed)

    def test_same_bytes_from_foreign_actual_path_reject(self):
        managed, native, observed = self.payload()
        row = observed["modules"][0]
        foreign = self.folder / "foreign" / row["name"]
        foreign.parent.mkdir()
        foreign.write_bytes(Path(row["path"]).read_bytes())
        row["path"] = str(foreign)
        with self.assertRaisesRegex(ValueError, "escaped"):
            audit_payload(self.folder, managed, native, observed)

    def test_loaded_subset_cannot_replace_the_complete_closure(self):
        managed, native, observed = self.payload()
        observed["modules"].pop()
        observed["observed"] = 61
        with self.assertRaisesRegex(ValueError, "observed"):
            audit_payload(self.folder, managed, native, observed)

    def test_native_disk_tamper_rejects_even_if_loaded_receipt_is_unchanged(self):
        managed, native, observed = self.payload()
        (self.folder / "occt/OcctSharp.Native.dll").write_bytes(b"changed")
        with self.assertRaisesRegex(ValueError, "bytes changed"):
            audit_payload(self.folder, managed, native, observed)


if __name__ == "__main__":
    unittest.main(verbosity=2)
