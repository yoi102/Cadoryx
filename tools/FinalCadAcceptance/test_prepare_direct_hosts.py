"""Metadata/source guards only; no compiler, windows or legacy output access."""
from pathlib import Path
import unittest

from prepare_direct_hosts import CONFIG_FILES, D6_SOURCE, DELTA, NEEDLE, PROJECTS, expected_source, selected_sources, valid_id, validate_source_inventory


class DirectHostSourceTests(unittest.TestCase):
    def test_only_modal_taskbar_delta_leaves_observer_bytes_intact(self):
        original = b"before\r\n" + NEEDLE + b"\r\nafter"
        self.assertEqual(b"before\r\n" + DELTA + NEEDLE + b"\r\nafter", expected_source(D6_SOURCE, original))
        self.assertEqual(original, expected_source("tools/recovery/Observer.cs", original))

    def test_missing_or_duplicate_modal_anchor_rejects(self):
        for data in (b"missing", NEEDLE + b"\n" + NEEDLE):
            with self.assertRaisesRegex(ValueError, "anchor"):
                expected_source(D6_SOURCE, data)

    def test_source_selection_requires_all_original_projects_and_configs(self):
        names = [*PROJECTS.values(), *CONFIG_FILES, D6_SOURCE]
        rows = [{"path": name, "sha256": "fixture"} for name in names]
        self.assertEqual(rows, selected_sources({"rootSource": rows}))
        for name in names:
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, "incomplete"):
                selected_sources({"rootSource": [row for row in rows if row["path"] != name]})

    def test_duplicate_selected_source_rejects_and_old_alias_names_are_ignored_before_io(self):
        names = [*PROJECTS.values(), *CONFIG_FILES, D6_SOURCE]
        rows = [{"path": name} for name in names]
        with self.assertRaisesRegex(ValueError, "incomplete"):
            selected_sources({"rootSource": rows + [rows[0]]})
        self.assertEqual(rows, selected_sources({"rootSource": rows + [{"path": "artifacts/never-read/legacy.cs"}]}))

    def test_only_the_three_known_generated_locks_can_join_frozen_inputs(self):
        expected = {"known.cs"}
        locks = {str(Path(name).parent / "packages.lock.json").replace("\\", "/") for name in PROJECTS.values()}
        validate_source_inventory(expected | locks, expected)
        for extra in ("injected.cs", "Directory.Build.targets", "obj/host.dll", "other/packages.lock.json"):
            with self.subTest(extra=extra), self.assertRaisesRegex(ValueError, "Unexpected"):
                validate_source_inventory(expected | {extra}, expected)

    def test_missing_frozen_input_cannot_be_hidden_by_a_generated_lock(self):
        with self.assertRaisesRegex(ValueError, "Unexpected"):
            validate_source_inventory(set(), {"known.cs"})

    def test_invalid_or_reserved_run_ids_reject_before_filesystem_access(self):
        for value in ("../old", "C:/old", "af/next", "af_next", "con", "lpt1", "UPPER", ""):
            with self.subTest(value=value), self.assertRaisesRegex(ValueError, "Invalid"):
                valid_id(value)
        self.assertEqual("af-hosts-001", valid_id("af-hosts-001"))


if __name__ == "__main__":
    unittest.main(verbosity=2)
