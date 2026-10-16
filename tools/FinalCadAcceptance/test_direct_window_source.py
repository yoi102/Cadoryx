"""Small metadata tamper checks; no builds, native loads or desktop input."""
import copy
from pathlib import Path
import re
import unittest
from unittest.mock import patch

from prepare_direct_candidate import ROOT, read
from prepare_direct_d6_fixtures import MATRIX, check_matrix
from prepare_direct_window import evidence_required, runtime_context, source_context
from audit_direct_window import check_result, context_identity


class WindowSourceTests(unittest.TestCase):
    def test_original_d6_ordered_intents_keep_geometry_sign_phase_language_and_route(self):
        matrix = read(ROOT / MATRIX)["matrix"]
        check_matrix(matrix)
        with patch("prepare_direct_window.verify_hosts", return_value={"parentRunId": "parent"}), \
             patch("prepare_direct_window.verify_fixtures", return_value={"parentRunId": "parent"}), \
             patch("prepare_direct_window.reference", side_effect=lambda p: {"path": str(p)}):
            parent, intents, _ = source_context(ROOT, "d6", "hosts", "fixtures")
        self.assertEqual(parent, "parent")
        self.assertEqual(len(intents), 36)
        for i, (original, intent) in enumerate(zip(matrix, intents)):
            self.assertEqual(intent, dict(index=i, **{k: original[k] for k in ("phase", "language", "route", "label")},
                originalFixtureSha256=original["fixture"]["sha256"]))

    def test_required_d6_states_match_unchanged_observer_set(self):
        source = (ROOT / "tools/CadFiniteSurfaceWindowProbe/WindowHost.cs").read_text(encoding="utf-8-sig")
        literal = re.search(r'Require\(evidence.SetEquals\(new\[\]\{([^}]+)\}', source).group(1)
        original = set(re.findall(r'"([A-Z_]+)"', literal))
        self.assertEqual(len(original), 6)
        for phase in ("create", "edit"):
            self.assertEqual(original, evidence_required("d6", phase))

    def test_from_phase_states_do_not_accept_d6_or_opposite_author_phase(self):
        create, edit = evidence_required("from", "create"), evidence_required("from", "edit")
        self.assertEqual(len(create), 10); self.assertEqual(len(edit), 10)
        self.assertEqual(create - edit, {"MISSING_FROM_PREVIEW_REJECTED", "FROM_FAR_CREATE_PREVIEW_REJECTED"})
        self.assertEqual(edit - create, {"INITIAL_FROM_RETAINED", "FROM_FAR_EDIT_FROZEN_EXPLAINED"})
        self.assertNotEqual(create, evidence_required("d6", "create"))

    def test_invalid_case_index_rejects_before_dependency_access(self):
        for index in (-1, 36, True, "0", None):
            with self.subTest(index=index), patch("prepare_direct_window.verify") as verify:
                with self.assertRaisesRegex(ValueError, "index"):
                    runtime_context(ROOT, "window", index)
                verify.assert_not_called()

    def test_distinct_d6_parents_reject_without_accessing_fixtures(self):
        with patch("prepare_direct_window.verify_hosts", return_value={"parentRunId": "a"}), \
             patch("prepare_direct_window.verify_fixtures", return_value={"parentRunId": "b"}), \
             patch("prepare_direct_window.read") as read_file:
            with self.assertRaisesRegex(ValueError, "different parents"):
                source_context(ROOT, "d6", "hosts", "fixtures")
            read_file.assert_not_called()

    def fixture(self, kind="d6", phase="create"):
        output = Path("G:/proCache/Cadoryx/persistent/unit-window/case-00")
        candidate = Path("G:/proCache/Cadoryx/runs/unit-host/build/hosts/d6-window36/Release")
        sdk = {"native": {"module-" + str(i) + ".dll": "A" * 64 for i in range(62)}}
        intent = dict(language="en-US", route="confirm", phase=phase, label="plane-positive" if kind == "d6" else "span")
        result = dict(state=("D6" if kind == "d6" else "FROM") + "_PRODUCTION_WINDOW_CONTROL_TRACE_AND_DOCUMENT_CHECKS_COMPLETE_PENDING_DESKTOP_REVIEW",
            **intent, evidence=sorted(evidence_required(kind, phase)), assetsRemaining=0, hostInjectedInput=False,
            externalDesktopReviewRequired=True, performanceAcceptance=False, productionApplied=False, AF="ACTIVE",
            saved=str(output / "actual-editor-result.cadoryx"),
            native=[dict(name=n, path=str(candidate / "occt" / n), sha256=s) for n, s in sdk["native"].items()])
        return result, intent, output, candidate, sdk

    def test_from_observer_labels_use_span_for_both_surface_fixtures(self):
        for phase in ("create", "edit"):
            result, intent, output, candidate, sdk = self.fixture("from", phase)
            check_result(result, "from", intent, output, candidate, sdk)
            result["label"] = "BSpline"
            with self.assertRaisesRegex(ValueError, "another ordered case"):
                check_result(result, "from", intent, output, candidate, sdk)

    def test_window_trace_identity_lifetime_and_pending_desktop_conditions_are_required(self):
        result, intent, output, candidate, sdk = self.fixture()
        check_result(result, "d6", intent, output, candidate, sdk)
        for key, value in (("phase", "edit"), ("route", "close"), ("assetsRemaining", False), ("assetsRemaining", 1),
                           ("hostInjectedInput", True), ("externalDesktopReviewRequired", False),
                           ("performanceAcceptance", True), ("productionApplied", True), ("AF", "COMPLETE")):
            changed = copy.deepcopy(result); changed[key] = value
            with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                check_result(changed, "d6", intent, output, candidate, sdk)
        for states in (result["evidence"][:-1], result["evidence"] + result["evidence"][:1], sorted(evidence_required("from", "create"))):
            changed = dict(result, evidence=states)
            with self.assertRaisesRegex(ValueError, "control trace"):
                check_result(changed, "d6", intent, output, candidate, sdk)

    def test_result_paths_reject_before_any_file_read(self):
        result, intent, output, candidate, sdk = self.fixture()
        for path in (output / ".." / "foreign.cadoryx", ROOT / "artifacts" / "do-not-access.cadoryx"):
            changed = dict(result, saved=str(path))
            with self.assertRaisesRegex(ValueError, "escaped owned"):
                check_result(changed, "d6", intent, output, candidate, sdk)
        changed = copy.deepcopy(result)
        changed["native"][0]["path"] = str(ROOT / "artifacts" / "do-not-access.dll")
        with self.assertRaisesRegex(ValueError, "native path"):
            check_result(changed, "d6", intent, output, candidate, sdk)

    def test_new_recovery_receipt_may_differ_but_terminal_and_result_cannot(self):
        context = dict(runId="window", recoveries=[dict(label="recovery24", terminal={"sha256": "A"}, originalAuditor={"path": "first"})])
        replay = copy.deepcopy(context); replay["recoveries"][0]["originalAuditor"] = {"path": "second"}
        self.assertEqual(context_identity(context), context_identity(replay))
        replay["recoveries"][0]["terminal"] = {"sha256": "B"}
        self.assertNotEqual(context_identity(context), context_identity(replay))


if __name__ == "__main__":
    unittest.main(verbosity=2)
