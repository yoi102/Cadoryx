"""Windows junction integration tests; only tiny system-Temp fixtures are touched."""
from __future__ import annotations

import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

from artifact_storage import require_artifact_storage

TOOLS = Path(__file__).resolve().parent
FIXTURES = Path(tempfile.mkdtemp(prefix="cadoryx-python-storage-tests-"))


class StorageTests(unittest.TestCase):
    def fixture(self, *, initialize: bool = True):
        base = FIXTURES / self._testMethodName
        base.mkdir()
        root, cache = base / "repo", base / "external-cache"
        scripts = root / "tools/ArtifactRetention"
        scripts.mkdir(parents=True)
        for name in ("ArtifactStorage.ps1", "Initialize-ArtifactStorage.ps1", "artifact_storage.py"):
            shutil.copyfile(TOOLS / name, scripts / name)
        (root / "Cadoryx.slnx").write_text("<Solution />", encoding="utf-8")
        config = dict(schema=1, project="Cadoryx", cacheRoot=str(cache),
                      repositoryAlias="artifacts", persistentLocalRoot=".local")
        (root / "artifact-storage.json").write_text(json.dumps(config), encoding="utf-8")
        if initialize:
            result = subprocess.run(["pwsh", "-NoProfile", "-File",
                                     str(scripts / "Initialize-ArtifactStorage.ps1"), "-Mode", "Apply"],
                                    capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
        return root, cache

    def test_logical_and_physical_paths_have_identical_manifest_references(self):
        root, cache = self.fixture()
        storage = require_artifact_storage(root)
        file = root / "artifacts/stage/discovery.log"
        file.parent.mkdir()
        file.write_text("fixture", encoding="utf-8")
        self.assertEqual("artifacts/stage/discovery.log", storage.reference(file))
        self.assertEqual(storage.reference(file), storage.reference(file.resolve()))
        # Future outputs can be named without creating any folders.
        self.assertEqual("artifacts/new/output.json", storage.reference(cache / "new/output.json", artifacts_only=True))
        self.assertFalse((cache / "new").exists())

    def test_repository_evidence_allowed_but_artifact_only_paths_remain_restricted(self):
        root, _ = self.fixture()
        storage = require_artifact_storage(root)
        self.assertEqual(".local/evidence/receipt.json", storage.reference(root / ".local/evidence/receipt.json"))
        with self.assertRaisesRegex(ValueError, "outside configured"):
            storage.reference(root / "source.cs", artifacts_only=True)

    def test_outside_and_prefix_sibling_paths_rejected(self):
        root, cache = self.fixture()
        storage = require_artifact_storage(root)
        for path in (cache.parent / "external-cache-sibling/output.json", root.parent / "outside.json"):
            with self.subTest(path=path), self.assertRaisesRegex(ValueError, "outside configured"):
                storage.reference(path)

    def test_nested_junction_to_external_directory_rejected(self):
        root, cache = self.fixture()
        outside = cache.parent / "preserve-me"
        outside.mkdir()
        self.link(cache / "nested", outside)
        with self.assertRaisesRegex(ValueError, "Unexpected link"):
            require_artifact_storage(root).reference(root / "artifacts/nested/file.json")
        self.assertTrue(outside.is_dir())

    def test_nested_junction_back_into_cache_also_rejected(self):
        root, cache = self.fixture()
        (cache / "inside").mkdir()
        self.link(cache / "nested", cache / "inside")
        with self.assertRaisesRegex(ValueError, "Unexpected link"):
            require_artifact_storage(root).reference(root / "artifacts/nested/file.json")

    def test_manual_cleanup_blocks_before_storage_reads(self):
        root, cache = self.fixture(initialize=False)
        lock = root / ".local/artifact-retention/manual-cleanup.lock"
        lock.parent.mkdir(parents=True)
        lock.write_text("fixture", encoding="utf-8")
        with self.assertRaisesRegex(RuntimeError, "manual cleanup"):
            require_artifact_storage(root)
        self.assertFalse(cache.exists())

    def physical_fixture(self, *, allowed=True):
        root, cache = self.fixture(initialize=False)
        cache.mkdir()
        (cache / ".cadoryx-artifact-storage.json").write_text(json.dumps(dict(
            schema=1, project="Cadoryx", cacheRoot=str(cache), repositoryRoot=str(root))), encoding="utf-8")
        lock = root / ".local/artifact-retention/manual-cleanup.lock"
        lock.parent.mkdir(parents=True)
        lock.write_text(json.dumps(dict(directPhysicalWorkAllowed=allowed)), encoding="utf-8")
        return root, cache

    def test_direct_mode_never_inspects_or_resolves_legacy_alias(self):
        root, cache = self.physical_fixture()
        alias = root / "artifacts"
        original = Path.lstat
        def guarded(path, *args, **kwargs):
            if path == alias or path.is_relative_to(alias):
                self.fail("Direct mode inspected the legacy alias")
            return original(path, *args, **kwargs)
        with mock.patch.object(Path, "lstat", guarded), mock.patch("os.path.isjunction", side_effect=AssertionError("Alias inspected")):
            storage = require_artifact_storage(root, direct_physical=True)
            self.assertEqual("artifacts/inputs/run/source.cs", storage.reference(cache / "inputs/run/source.cs"))
            with self.assertRaisesRegex(ValueError, "legacy artifacts alias"):
                storage.reference(alias / "do-not-read.json")
        self.assertFalse(alias.exists())

    def test_direct_mode_requires_explicit_manual_lock_authorization(self):
        root, _ = self.physical_fixture(allowed=False)
        with self.assertRaisesRegex(RuntimeError, "has not been enabled"):
            require_artifact_storage(root, direct_physical=True)

    def test_direct_mode_does_not_bypass_checkout_identity(self):
        root, cache = self.physical_fixture()
        marker = cache / ".cadoryx-artifact-storage.json"
        data = json.loads(marker.read_text(encoding="utf-8")); data["repositoryRoot"] += "-other"
        marker.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "identity mismatch"):
            require_artifact_storage(root, direct_physical=True)

    def test_direct_mode_does_not_allow_nested_links(self):
        root, cache = self.physical_fixture()
        outside = cache.parent / "outside"; outside.mkdir()
        self.link(cache / "nested", outside)
        storage = require_artifact_storage(root, direct_physical=True)
        with self.assertRaisesRegex(ValueError, "Unexpected link"):
            storage.reference(cache / "nested/evidence.json")

    def test_missing_alias_never_creates_c_fallback(self):
        root, cache = self.fixture(initialize=False)
        cache.mkdir()
        (cache / ".cadoryx-artifact-storage.json").write_text(json.dumps(dict(
            schema=1, project="Cadoryx", cacheRoot=str(cache), repositoryRoot=str(root))), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "directory junction"):
            require_artifact_storage(root)
        self.assertFalse((root / "artifacts").exists())

    def test_checkout_ownership_must_match(self):
        root, cache = self.fixture()
        marker = cache / ".cadoryx-artifact-storage.json"
        data = json.loads(marker.read_text(encoding="utf-8-sig"))
        data["repositoryRoot"] = str(root.parent / "other-checkout")
        marker.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "identity mismatch"):
            require_artifact_storage(root)

    def test_missing_volume_fails_without_creating_output(self):
        root, _ = self.fixture(initialize=False)
        drive = next(letter for letter in "ZYXW" if not Path(f"{letter}:/").exists())
        config_path = root / "artifact-storage.json"
        config = json.loads(config_path.read_text(encoding="utf-8"))
        config["cacheRoot"] = f"{drive}:/proCache/Cadoryx"
        config_path.write_text(json.dumps(config), encoding="utf-8")
        with self.assertRaisesRegex(RuntimeError, "volume unavailable"):
            require_artifact_storage(root)
        self.assertFalse((root / "artifacts").exists())

    def test_four_actual_acceptance_entries_stop_under_manual_lock(self):
        root, cache = self.fixture(initialize=False)
        lock = root / ".local/artifact-retention/manual-cleanup.lock"
        lock.parent.mkdir(parents=True)
        lock.write_text("fixture", encoding="utf-8")
        final = root / "tools/FinalCadAcceptance"
        final.mkdir()
        entries = ("prepare.py", "freeze.py", "prepare-recovery-discovery.py", "receive-sdk91.py")
        for name in (*entries, "sdk_package_evidence.py"):
            shutil.copyfile(TOOLS.parent / "FinalCadAcceptance" / name, final / name)
        for name in entries:
            with self.subTest(entry=name):
                process = subprocess.run([sys.executable, "-B", str(final / name)],
                                         capture_output=True, text=True, cwd=root)
                self.assertNotEqual(0, process.returncode)
                self.assertIn("manual cleanup is active", process.stderr)
                self.assertFalse(cache.exists())
                self.assertFalse((root / "artifacts").exists())

    def link(self, alias: Path, target: Path):
        # All arguments come from this test's isolated Temp fixture, never production.
        self.assertTrue(alias.is_relative_to(FIXTURES) and target.is_relative_to(FIXTURES))
        result = subprocess.run(["pwsh", "-NoProfile", "-Command",
                                 "& { param($alias,$target) New-Item -ItemType Junction -Path $alias -Target $target | Out-Null }",
                                 str(alias), str(target)], capture_output=True, text=True)
        self.assertEqual(0, result.returncode, result.stderr)


if __name__ == "__main__":
    result = unittest.TextTestRunner(verbosity=2).run(unittest.defaultTestLoader.loadTestsFromTestCase(StorageTests))
    report = dict(tests=result.testsRun, failures=len(result.failures), errors=len(result.errors),
                  fixtureRoot=str(FIXTURES), productionArtifactsTouched=False,
                  actualAcceptanceEntriesExercised=4)
    (FIXTURES / "verification.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps(report))
    sys.exit(not result.wasSuccessful())
