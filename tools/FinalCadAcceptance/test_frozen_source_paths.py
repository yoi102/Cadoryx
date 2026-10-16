"""Reject legacy/cache/traversal names before a frozen replay can stat them."""
import unittest
from prepare_direct_candidate import safe_snapshot_name


class FrozenSourcePathTests(unittest.TestCase):
    def test_real_source_dotfiles_and_project_names_remain_valid(self):
        for name in (".gitignore", "Directory.Build.props", "Cadoryx.Tests/Fixtures/Exchange/input.brep",
                     "tools/CadAgentWorkflowProbe/Program.cs"):
            self.assertEqual(name, str(safe_snapshot_name(name)))

    def test_legacy_alias_is_rejected_even_after_posix_normalization(self):
        for name in ("artifacts/a.cs", "./artifacts/a.cs", "ARTIFACTS/a.cs"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                safe_snapshot_name(name)

    def test_absolute_windows_and_parent_traversal_are_rejected(self):
        for name in ("/outside.cs", "C:/outside.cs", "C:outside.cs", "../outside.cs", "a/../../outside.cs", "a\\file.cs", ""):
            with self.subTest(name=name), self.assertRaises(ValueError):
                safe_snapshot_name(name)

    def test_cache_output_and_private_inputs_cannot_enter_frozen_source(self):
        for name in (".local/input.json", ".git/config", "obj/a.cs", "a/bin/a.dll", "a/__pycache__/a.pyc"):
            with self.subTest(name=name), self.assertRaises(ValueError):
                safe_snapshot_name(name)


if __name__ == "__main__":
    unittest.main()
