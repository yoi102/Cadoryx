"""Original renderer source tamper checks; no compilation or native execution."""
import unittest

from prepare_direct_candidate import ROOT, read
from prepare_direct_material import CARRIER, PROGRAM_SHA, SOURCE_NAMES, project


class OriginalMaterialProjectionTests(unittest.TestCase):
    def original(self):
        return (ROOT / CARRIER / "Original82.cs.txt").read_bytes()

    def test_only_three_runtime_identity_literals_change_and_all_original_bytes_restore(self):
        original = self.original()
        projected = project(original, "8.0.1-preview.91")
        self.assertNotEqual(projected, original)
        restored = projected.replace(b"8.0.1-preview.91", b"8.0.1-preview.31.cadoryx.curve-inspection.26")
        restored = restored.replace(b"Expected direct G current91.", b"Expected SDK26.")
        restored = restored.replace(b"direct G current91 viewport", b"revision9 SDK26 viewport")
        self.assertEqual(restored, original)

    def test_a_changed_original_assertion_cannot_be_accepted_as_runtime_projection(self):
        changed = self.original().replace(b"Results.Count == 82", b"Results.Count >= 1")
        with self.assertRaisesRegex(ValueError, "historical receipt"):
            project(changed, "8.0.1-preview.91")

    def test_even_line_ending_changes_require_actual_original_byte_recovery(self):
        changed = self.original().replace(b"\r\n", b"\n")
        with self.assertRaisesRegex(ValueError, "historical receipt"):
            project(changed, "8.0.1-preview.91")

    def test_foreign_sdk_cannot_reuse_original_native62_envelope(self):
        for version in ("8.0.1-preview.93", "8.0.1-preview.92", "8.0.1-preview.90", "8.0.1-preview.91-extra"):
            with self.subTest(version=version), self.assertRaisesRegex(ValueError, "closure"):
                project(self.original(), version)

    def test_retained_metadata_keeps_all82_names_and346_whole_image_digests(self):
        metadata = read(ROOT / CARRIER / "original82-baseline.json")
        self.assertEqual(PROGRAM_SHA, metadata["originalProgramSha256"])
        self.assertEqual(82, len(set(metadata["expectedCaseNames"])))
        self.assertEqual(346, len({r["name"] for r in metadata["frames"]}))
        self.assertTrue(all((r["width"],r["height"]) == (480,320) and len(r["sha256"]) == 64 for r in metadata["frames"]))
        self.assertFalse(metadata["originalPngBytesRecovered"])
        self.assertEqual(10, len(SOURCE_NAMES))


if __name__ == "__main__":
    unittest.main(verbosity=2)
