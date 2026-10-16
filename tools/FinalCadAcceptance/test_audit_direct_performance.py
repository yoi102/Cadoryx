"""Reject misleading model/lifecycle/timing records without native execution."""
import unittest

from audit_direct_performance import validate_report, timing, MODEL_HASH


class PerformanceEvidenceTests(unittest.TestCase):
    def direct(self):
        return dict(sourceSha256=MODEL_HASH, sourceBytes=88258425, visibleInstances=4964,
                    firstSubmitMs=6400, firstVisibleSubmitMs=900, inputServiceP95Ms=0.1,
                    lifecycle=[dict(cycle=i, primaryGeometry=1185, secondaryGeometry=1185,
                                    primarySources=1185, secondarySources=1185,
                                    primaryXdeContexts=1, secondaryXdeContexts=1) for i in range(1, 21)])

    def opened(self):
        return dict(sourceSha256=MODEL_HASH, sourceBytes=88258425, visibleInstances=4964,
                    bodies=1185, nativeGeometry=1185, nativeSources=1185, xdeContexts=1,
                    scene=dict(VisibleInstances=4964, CompleteMs=5000),
                    firstVisibleFromClickMs=61000, fullSceneFromClickMs=66000,
                    **{'import': dict(Worker=dict(KernelImportMs=59000))})

    def test_original_target_is_independent_of_correctness(self):
        report = self.direct()
        self.assertTrue(validate_report(report, "direct")["targetMet"])
        report["firstSubmitMs"] = 6482.01
        self.assertFalse(validate_report(report, "direct")["targetMet"])

    def test_twenty_rows_cannot_hide_a_duplicated_or_missing_cycle(self):
        report = self.direct()
        report["lifecycle"][-1]["cycle"] = 19
        with self.assertRaisesRegex(ValueError, "ordered lifecycle"):
            validate_report(report, "direct")

    def test_secondary_viewport_identity_is_required_on_every_cycle(self):
        report = self.direct()
        report["lifecycle"][10]["secondarySources"] = 1184
        with self.assertRaisesRegex(ValueError, "two-viewport"):
            validate_report(report, "direct")

    def test_smaller_replacement_model_cannot_claim_original_performance(self):
        report = self.direct()
        report["sourceBytes"] -= 1
        with self.assertRaisesRegex(ValueError, "model identity"):
            validate_report(report, "direct")

    def test_nonfinite_negative_and_boolean_timings_reject(self):
        for value in (float("nan"), float("inf"), -0.1, True, None):
            with self.subTest(value=value), self.assertRaisesRegex(ValueError, "Invalid actual timing"):
                timing(value)

    def test_open_tracks_worker_and_full_pipeline_separately(self):
        values = validate_report(self.opened(), "open")
        self.assertEqual(59000, values["workerKernelImportMs"])
        self.assertEqual(66000, values["fullSceneFromClickMs"])
        self.assertNotIn("targetMet", values)

    def test_complete_instances_do_not_replace_geometry_source_context_counts(self):
        for key in ("bodies", "nativeGeometry", "nativeSources", "xdeContexts"):
            report = self.opened()
            report[key] -= 1
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, "complete scene"):
                validate_report(report, "open")

    def test_first_visible_after_completion_is_not_valid_timing(self):
        report = self.opened()
        report["firstVisibleFromClickMs"] = 67000
        with self.assertRaisesRegex(ValueError, "First visible"):
            validate_report(report, "open")


if __name__ == "__main__":
    unittest.main()
