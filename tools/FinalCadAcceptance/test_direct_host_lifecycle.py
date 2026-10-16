"""Tiny registry/receipt fixtures; no compiler, native load or output deletion."""
import hashlib
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest

from prepare_direct_hosts import registry


class DirectHostLifecycleTests(unittest.TestCase):
    def fixture(self, state="Active", outcome="Passed"):
        folder = Path(tempfile.mkdtemp(prefix="cadoryx-host-lifecycle-"))
        root, cache = folder / "repo", folder / "cache"
        run = "host-001"; build = cache / "runs" / run / "build"
        evidence = root / ".local/evidence" / run
        build.mkdir(parents=True); evidence.mkdir(parents=True)
        def save(path, value):
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(value), encoding="utf-8")
        marker = build / ".cadoryx-build-cache.json"
        save(marker, dict(id=run, kind="rebuildable-output-only"))
        receipt = evidence / "qualification.json"
        save(receipt, dict(runId=run, outcome=outcome, scope="source-only fixture"))
        row = dict(schema=1, id=run, state=state, root=str(root), build=str(build), evidence=str(evidence),
                   outcome=outcome, qualification=dict(path=str(receipt), sha256=hashlib.sha256(receipt.read_bytes()).hexdigest().upper()))
        path = root / ".local/artifact-retention/runs" / (run + ".json")
        save(path, row)
        return root, SimpleNamespace(cache=cache), run, path, row, receipt, build, evidence

    def write(self, path, row):
        path.write_text(json.dumps(row), encoding="utf-8")

    def test_active_run_can_prepare_and_verify(self):
        root, storage, run, _, _, _, build, evidence = self.fixture()
        self.assertEqual((build, evidence), registry(root, storage, run))
        self.assertEqual((build, evidence), registry(root, storage, run, require_active=False))

    def test_completed_passed_or_failed_evidence_is_readable_but_never_a_new_preparation(self):
        for outcome in ("Passed", "Failed"):
            root, storage, run, _, _, _, build, evidence = self.fixture("Completed", outcome)
            self.assertEqual((build, evidence), registry(root, storage, run, require_active=False))
            with self.assertRaisesRegex(ValueError, "Fresh active run"):
                registry(root, storage, run)

    def test_completed_receipt_must_remain_owned_and_byte_identical(self):
        for fault in ("foreign", "parent", "changed", "identity", "outcome"):
            root, storage, run, path, row, receipt, _, _ = self.fixture("Completed")
            if fault == "foreign": row["qualification"]["path"] = str(root / "never-read/foreign.json")
            elif fault == "parent": row["qualification"]["path"] = str(receipt.parent / "../never-read/foreign.json")
            elif fault == "changed": receipt.write_text("{}", encoding="utf-8")
            else:
                value = dict(runId="foreign" if fault == "identity" else run, outcome="Failed" if fault == "outcome" else "Passed")
                self.write(receipt, value)
                row["qualification"]["sha256"] = hashlib.sha256(receipt.read_bytes()).hexdigest().upper()
            self.write(path, row)
            with self.subTest(fault=fault), self.assertRaisesRegex(ValueError, "Completed host qualification"):
                registry(root, storage, run, require_active=False)

    def test_cleaned_or_unknown_run_cannot_supply_runtime_outputs(self):
        for state in ("Cleaned", "Paused", "Unknown"):
            root, storage, run, _, _, _, _, _ = self.fixture(state)
            with self.subTest(state=state), self.assertRaisesRegex(ValueError, "Fresh active run"):
                registry(root, storage, run, require_active=False)

    def test_registry_and_marker_ownership_remain_required_after_completion(self):
        for fault in ("registry", "marker"):
            root, storage, run, path, row, _, build, _ = self.fixture("Completed")
            if fault == "registry": row["build"] = str(storage.cache / "foreign/build"); self.write(path, row)
            else: self.write(build / ".cadoryx-build-cache.json", dict(id="foreign", kind="rebuildable-output-only"))
            with self.subTest(fault=fault), self.assertRaisesRegex(ValueError, "host run|ownership marker"):
                registry(root, storage, run, require_active=False)


if __name__ == "__main__":
    unittest.main(verbosity=2)
