"""Small metadata tamper cases; no model, compiler, native or desktop calls."""
import json
from pathlib import Path
import tempfile
import unittest

from audit_direct_provider import audit_captures, audit_outcome, MODEL, ENDPOINT


class ProviderEvidenceTests(unittest.TestCase):
    def outcome(self):
        result = dict(scenario="drawing", provider="lmstudio", model=MODEL, endpoint=ENDPOINT,
                      actualProductionTools=True, assetsAfterClose=0, passed=True,
                      failure=None, turns=[dict(turn=i) for i in range(1, 9)])
        terminal = dict(scenario="drawing", exitCode=0, context=8192, toolRounds=16, perTurnMinutes=4)
        return result, terminal

    def test_original_complete_and_honest_failed_outcomes(self):
        result, terminal = self.outcome()
        audit_outcome(result, terminal, "drawing")
        result.update(passed=False, failure="Original model failed", turns=result["turns"][:2])
        terminal["exitCode"] = 1
        audit_outcome(result, terminal, "drawing")

    def test_partial_cannot_become_pass(self):
        result, terminal = self.outcome()
        result["turns"].pop()
        with self.assertRaisesRegex(ValueError, "Partial"):
            audit_outcome(result, terminal, "drawing")

    def test_failed_exit_and_scope_changes_reject(self):
        for target, field, value in (("result", "model", "replacement"), ("result", "assetsAfterClose", 1),
                                     ("terminal", "exitCode", 1), ("terminal", "toolRounds", 32)):
            with self.subTest(field=field):
                result, terminal = self.outcome()
                (result if target == "result" else terminal)[field] = value
                with self.assertRaises(ValueError):
                    audit_outcome(result, terminal, "drawing")

    def captures(self, *, recovery=False, proved=False, typed_failure=False):
        folder = Path(tempfile.mkdtemp(prefix="cadoryx-provider-evidence-"))
        def write(name, value):
            (folder / name).write_text(json.dumps(value), encoding="utf-8")
        write("request-001.json", dict(PreferDirectResponseForRecovery=recovery))
        wire = dict(model=MODEL, max_tokens=1024, temperature=0)
        if recovery:
            wire["reasoning_effort"] = "none"
        write("wire-request-001.json", wire)
        write("wire-response-001.json", dict(choices=[dict(message=dict(content="Synthetic response"))]))
        write("wire-response-001-status.json", dict(statusCode=200, bodyBytes=(folder / "wire-response-001.json").stat().st_size))
        if typed_failure:
            write("response-001-failure.json", dict(type="TypedClientError", message="Original rejection"))
        else:
            write("response-001.json", dict(content="Synthetic response"))
        if proved:
            write("reasoning-capability-001-response.json", dict(models=[dict(
                loaded_instances=[dict(id=MODEL)], capabilities=dict(reasoning=dict(allowed_options=["off"])))]))
            write("reasoning-capability-001-status.json", dict(method="GET", path="/api/v1/models", statusCode=200,
                bodyBytes=(folder / "reasoning-capability-001-response.json").stat().st_size, beforeCompletionOrdinal=1))
        return folder

    def test_actual_complete_http_and_explicit_typed_failure_are_retained(self):
        for typed in (False, True):
            with self.subTest(typed=typed):
                captures, caps = audit_captures(self.captures(typed_failure=typed))
                self.assertEqual(1, len(captures))
                self.assertEqual([], caps)

    def test_reasoning_recovery_needs_observed_capability(self):
        with self.assertRaisesRegex(ValueError, "Recovery"):
            audit_captures(self.captures(recovery=True))
        captures, caps = audit_captures(self.captures(recovery=True, proved=True))
        self.assertEqual(1, len(captures))
        self.assertTrue(caps[0]["disabledReasoningProved"])

    def test_truncated_raw_http_body_rejects(self):
        folder = self.captures()
        with (folder / "wire-response-001.json").open("ab") as stream:
            stream.write(b" ")
        with self.assertRaisesRegex(ValueError, "Incomplete actual HTTP"):
            audit_captures(folder)

    def test_both_decoded_and_failure_cannot_describe_one_response(self):
        folder = self.captures(typed_failure=True)
        (folder / "response-001.json").write_text("{}")
        with self.assertRaisesRegex(ValueError, "One typed result"):
            audit_captures(folder)

    def test_actual_request_budget_cannot_be_relaxed(self):
        folder = self.captures()
        file = folder / "wire-request-001.json"
        wire = json.loads(file.read_text())
        wire["max_tokens"] = 2048
        file.write_text(json.dumps(wire))
        with self.assertRaisesRegex(ValueError, "budgets"):
            audit_captures(folder)


if __name__ == "__main__":
    unittest.main()
