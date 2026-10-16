"""Audit original actual model outcomes in a physical-G run, without requests."""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import re
from urllib.parse import urlsplit

from audit_direct_candidate import audit as audit_parent, audit_payload, ROOT, read, require, sha, reference

MODEL = "prism-ml/bonsai-27b"
VARIANT = MODEL + "@q1_0"
ENDPOINT = "http://127.0.0.1:15630/v1"


def audit_outcome(result, terminal, scenario):
    require(result["scenario"] == terminal["scenario"] == scenario and result["provider"] == "lmstudio"
            and result["model"] == MODEL and result["endpoint"] == ENDPOINT, "Original provider identity differs")
    require(result["actualProductionTools"] is True and result["assetsAfterClose"] == 0,
            "Actual production tools and complete asset release required")
    require(type(result["passed"]) is bool and terminal["exitCode"] == (0 if result["passed"] else 1),
            "Process exit does not match actual outcome")
    turns = result["turns"]
    require(0 <= len(turns) <= 8 and [row["turn"] for row in turns] == list(range(1, len(turns) + 1)),
            "Original turn order differs")
    require((len(turns) == 8 and result["failure"] is None) if result["passed"] else bool(result["failure"]),
            "Partial or failed workflows cannot become PASS")
    require((terminal["context"], terminal["toolRounds"], terminal["perTurnMinutes"]) == (8192, 16, 4),
            "Original workflow budgets differ")


def audit_captures(folder):
    """Keep the original raw/typed capture rules, including product recovery."""
    requests = sorted(folder.glob("request-*.json"))
    require(requests and len(requests) == len(list(folder.glob("wire-request-*.json"))),
            "Missing actual request/wire captures")
    capability_files = sorted(folder.glob("reasoning-capability-*-response.json"))
    require(len(capability_files) == len(list(folder.glob("reasoning-capability-*-status.json"))),
            "Incomplete reasoning capability capture")
    off_ordinals, capabilities = set(), []
    for index, file in enumerate(capability_files, 1):
        require(file.name == f"reasoning-capability-{index:03}-response.json", "Capability ordinals differ")
        status_file = folder / f"reasoning-capability-{index:03}-status.json"
        status = read(status_file)
        endpoint_path = urlsplit(ENDPOINT).path.rstrip("/")
        require(status["method"] == "GET" and status["path"] == endpoint_path[:-3] + "/api/v1/models"
                and status["bodyBytes"] == file.stat().st_size, "Capability wire identity differs")
        ordinal = status["beforeCompletionOrdinal"]
        require(type(ordinal) is int and 1 <= ordinal <= len(requests), "Capability completion ordinal differs")
        off = False
        if status["statusCode"] == 200:
            try:
                data = read(file)
            except (ValueError, UnicodeError):
                data = None
            if isinstance(data, dict) and isinstance(data.get("models"), list):
                matches = [model for model in data["models"] if isinstance(model, dict)
                           and isinstance(model.get("loaded_instances"), list) and any(
                               isinstance(instance, dict) and instance.get("id") == MODEL
                               for instance in model["loaded_instances"])]
                if len(matches) == 1:
                    caps = matches[0].get("capabilities")
                    reasoning = caps.get("reasoning") if isinstance(caps, dict) else None
                    options = reasoning.get("allowed_options") if isinstance(reasoning, dict) else None
                    off = isinstance(options, list) and "off" in options
        if off:
            off_ordinals.add(ordinal)
        capabilities.append(dict(beforeCompletionOrdinal=ordinal, disabledReasoningProved=off,
                                 response=reference(file), status=reference(status_file)))
    captures = []
    for ordinal, request in enumerate(requests, 1):
        require(request.name == f"request-{ordinal:03}.json", "Request ordinals differ")
        wire = folder / f"wire-request-{ordinal:03}.json"
        raw = folder / f"wire-response-{ordinal:03}.json"
        status = folder / f"wire-response-{ordinal:03}-status.json"
        decoded = folder / f"response-{ordinal:03}.json"
        failure = folder / f"response-{ordinal:03}-failure.json"
        require(decoded.exists() != failure.exists(), "One typed result or explicit client failure required")
        metadata = read(status)
        require(metadata["statusCode"] == 200 and metadata["bodyBytes"] == raw.stat().st_size,
                "Incomplete actual HTTP response")
        wire_data, response = read(wire), read(raw)
        require(wire_data["model"] == MODEL and response["choices"] and wire_data["max_tokens"] == 1024
                and wire_data["temperature"] == 0, "Actual model/request budgets differ")
        if "reasoning_effort" in wire_data:
            require(wire_data["reasoning_effort"] == "none" and ordinal in off_ordinals
                    and read(request).get("PreferDirectResponseForRecovery") is True,
                    "Recovery must come from product request and observed model capability")
        if failure.exists():
            typed_failure = read(failure)
            require(typed_failure["type"] and typed_failure["message"], "Client failure record missing")
        captures.append(dict(request=reference(request), wire=reference(wire), rawResponse=reference(raw),
                             httpStatus=reference(status), decoded=reference(decoded) if decoded.exists() else None,
                             typedClientFailure=reference(failure) if failure.exists() else None))
    return captures, capabilities


def audit(root, run_id):
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", run_id) is not None, "Invalid run ID")
    evidence = root / ".local/evidence" / run_id
    start_file, terminal_file = evidence / "provider-start.json", evidence / "provider-terminal.json"
    start, terminal = read(start_file), read(terminal_file)
    parent_id = start["parentRunId"]
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", parent_id) is not None and parent_id != run_id,
            "A distinct valid parent candidate required")
    parent = audit_parent(root, parent_id)
    require(read(evidence / "parent-audit.json") == parent and sha(evidence / "parent-audit.json") == start["parentAuditSha256"],
            "Original completed parent audit differs")
    require(terminal["runId"] == start["runId"] == run_id and terminal["parentRunId"] == parent_id
            and terminal["desktopInputStarted"] is False and terminal["AFComplete"] is False,
            "Actual terminal identity differs")
    require(start["endpoint"] == ENDPOINT and (start["context"], start["toolRounds"], start["perTurnMinutes"]) == (8192, 16, 4)
            and start["originalPromptsAndAssertionsChanged"] is False, "Original scenario scope differs")
    model = start["actualModel"]
    require(terminal["actualModel"] == model and model["identifier"] == MODEL and model["selectedVariant"] == VARIANT
            and model["contextLength"] == 8192, "Original loaded model/variant/context differs")
    prep = read(root / ".local/evidence" / parent_id / "preparation.json")
    provider = Path(start["provider"])
    require(provider.parent == Path(prep["build"]) / "bin/CadAgentWorkflowProbeRawTransport"
            and re.fullmatch(r"release(?:_.*)?", provider.name, re.I), "Unexpected frozen provider path")
    payload = start["payload"]
    require(len({row["path"].casefold() for row in payload}) == len(payload), "Duplicate provider payload paths")
    for row in payload:
        path = Path(row["path"])
        require(path.is_relative_to(provider) and sha(path) == row["sha256"], "Frozen provider payload changed")
    require({str(p) for p in provider.rglob("*") if p.is_file()} == {r["path"] for r in payload},
            "Complete provider inventory differs")
    require(sha(start["runner"]["path"]) == start["runner"]["sha256"], "Executed runner changed")
    sdk_return = evidence / "sdk-temporary-return.json"
    lease = read(sdk_return)
    grant = root / ".local/sdk-coordination/analytic-owner-direct-g-grant.json"
    require(sha(sdk_return) == start["sdkReturnSha256"] and lease["rootRunId"] == run_id
            and lease["state"] == "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE"
            and lease["originalGrantSha256"] == sha(grant) and lease["grantId"] == read(grant)["id"]
            and "Provider" in lease["rootStages"] and lease["sdkWillStartBuildNativeDesktop"] is False
            and lease["requireExplicitReturnBeforeSdkResume"] is True, "Actual Provider lease differs")
    shared = [p for p in Path(parent["configurations"][0]["appDirectory"]).glob("Cadoryx*.dll")
              if (provider / p.name).is_file()]
    require(len(shared) >= 16 and all(sha(p) == sha(provider / p.name) for p in shared), "Shared application DLLs differ")
    gates = terminal["scenarios"]
    require(start["scenarios"] in (["drawing"], ["workspace"], ["drawing", "workspace"])
            and [r["scenario"] for r in gates] == start["scenarios"], "Scenario sequence differs")
    cases = []
    for gate in gates:
        scenario = gate["scenario"]
        folder = evidence / ("provider-" + scenario)
        exit_file, case_start_file = evidence / (scenario + "-exit.json"), evidence / (scenario + "-start.json")
        case_start = read(case_start_file)
        require(read(exit_file) == gate and Path(gate["output"]) == folder and gate["evidenceComplete"] is True,
                "Scenario lacks complete terminal evidence")
        for key in ("stdout", "stderr"):
            require(Path(gate[key]) == evidence / (scenario + "." + key + ".log")
                    and sha(gate[key]) == gate[key + "Sha256"], "Actual scenario logs changed")
        require(case_start["providerStartSha256"] == sha(start_file) and case_start["pid"] > 0
                and case_start["coordinatorPid"] > 0 and case_start["arguments"] == [
                    str(provider / "CadAgentWorkflowProbe.dll"), "--provider", "lmstudio", "--endpoint", ENDPOINT,
                    "--model", MODEL, "--scenario", scenario, "--output", str(folder)], "Actual invocation differs")
        result_file, binding_file = folder / "result.json", evidence / (scenario + "-actual-native.json")
        require(Path(gate["result"]) == result_file and Path(gate["binding"]) == binding_file, "Evidence paths differ")
        result, binding = read(result_file), read(binding_file)
        audit_outcome(result, gate, scenario)
        require(binding["pid"] == case_start["pid"], "Actual native observation belongs to another process")
        audit_payload(provider, prep["sdk"]["managed"], prep["sdk"]["native"], binding)
        captures, capabilities = audit_captures(folder)
        calls_file = folder / "tool-calls.json"
        calls = read(calls_file)
        rejected = []
        for ordinal, call in enumerate(calls, 1):
            receipt = json.loads(call["result"])
            if receipt.get("success") is False:
                rejected.append(dict(ordinal=ordinal, tool=call["Name"], arguments=json.loads(call["ArgumentsJson"]), receipt=receipt))
        outputs = []
        for row in result.get("outputs", []):
            path = Path(row["path"])
            require(path.parent == folder and path.stat().st_size == row["bytes"] and sha(path) == row["sha256"].upper(),
                    "Actual output escaped scenario or changed bytes")
            outputs.append(reference(path))
        cases.append(dict(scenario=scenario, passed=result["passed"], completedTurns=len(result["turns"]), requiredTurns=8,
                          failure=result["failure"], assetsAfterClose=0, actualNative62Matched=True, calls=len(calls),
                          failedReceipts=rejected, result=reference(result_file), terminal=reference(exit_file),
                          start=reference(case_start_file), binding=reference(binding_file), toolCalls=reference(calls_file),
                          captures=captures, reasoningCapabilities=capabilities, outputs=outputs))
    require(terminal["allPassed"] is all(c["passed"] for c in cases), "Aggregate outcome differs")
    return dict(schema=1, state="DIRECT_ORIGINAL_PROVIDER_ACTUAL_OUTCOMES_RAW_CAPTURE_VERIFIED", runId=run_id,
                parentRunId=parent_id, parentAudit=reference(evidence / "parent-audit.json"), scenarios=cases,
                allPassed=all(c["passed"] for c in cases), originalPromptsAssertionsAndBudgetsChanged=False,
                oldArtifactsAccessed=False, desktopInputStarted=False, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--save", action="store_true")
    args = parser.parse_args()
    result = audit(ROOT, args.run_id)
    if args.save:
        with (ROOT / ".local/evidence" / args.run_id / "provider-verification.json").open("x", encoding="utf-8") as stream:
            json.dump(result, stream, indent=2, ensure_ascii=False); stream.write("\n")
    print(json.dumps(result, indent=2))
