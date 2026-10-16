"""Audit one actual original D6/From window case; desktop review stays separate."""
from __future__ import annotations

import argparse
from pathlib import Path
import uuid

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import ordinary_files
from prepare_direct_window import evidence_required, runtime_context, verify
from audit_direct_candidate import audit_payload


def check_result(result, kind, intent, output, candidate, sdk):
    """Check identities/paths before reading any observer-provided file path."""
    prefix = "D6" if kind == "d6" else "FROM"
    require(result["state"] == prefix + "_PRODUCTION_WINDOW_CONTROL_TRACE_AND_DOCUMENT_CHECKS_COMPLETE_PENDING_DESKTOP_REVIEW",
            "Original production window did not complete")
    require(all(result[key] == intent[key] for key in ("language", "route", "phase", "label")),
            "Window result belongs to another ordered case")
    required = evidence_required(kind, intent["phase"])
    require(len(result["evidence"]) == len(required) and set(result["evidence"]) == required,
            "Original control trace is incomplete or duplicated")
    require(type(result["assetsRemaining"]) is int and result["assetsRemaining"] == 0
            and result["hostInjectedInput"] is False and result["externalDesktopReviewRequired"] is True
            and result["performanceAcceptance"] is False and result["productionApplied"] is False
            and result["AF"] == "ACTIVE", "Window lifetime or separate desktop acceptance conditions differ")
    saved = Path(result["saved"])
    require(saved == output / "actual-editor-result.cadoryx", "Saved result escaped owned case output")
    rows = result["native"]
    require(len(rows) == 62 and {r["name"] for r in rows} == set(sdk["native"]), "Original native62 result inventory differs")
    for row in rows:
        require(row["name"] in sdk["native"] and Path(row["path"]) == candidate / "occt" / row["name"]
                and row["sha256"] == sdk["native"][row["name"]], "Result native path escaped exact host")
    return saved


def context_identity(context):
    # Replaying the original recovery assertions creates new immutable auditor
    # receipts. Their result/terminal/native identities must remain unchanged.
    result = dict(context)
    result["recoveries"] = [{k: v for k, v in row.items() if k != "originalAuditor"} for row in context["recoveries"]]
    return result


def audit(root, run_id, index):
    prep = verify(root, run_id)
    expected = runtime_context(root, run_id, index)
    folder = root / ".local/evidence" / run_id / ("case-" + str(index).zfill(2))
    output = folder / "runtime-1"; ordinary_files(output)
    context_path = folder / "runtime-context.json"; context = read(context_path)
    require(context_identity(context) == context_identity(expected), "Actual window context differs from independently qualified dependencies")
    for row in context["recoveries"]:
        auditor = row["originalAuditor"]; file = Path(auditor["path"])
        owned = root / ".local/evidence" / prep["recoveryRunId"]
        require(file.is_relative_to(owned) and ".." not in file.relative_to(owned).parts,
                "Prior original recovery receipt escaped owned evidence")
        require(reference(file) == auditor, "Original recovery assertion receipt changed")
    candidate = Path(context["candidate"])
    assembly = candidate / "WindowHost.dll"
    flag = "--d6-newbody-ui-smoke" if prep["kind"] == "d6" else "--d8-from-ui-smoke"
    intent = context["intent"]
    arguments = [str(assembly), flag, str(output), context["fixture"]["path"], intent["language"], intent["route"], intent["phase"]]
    start_path = folder / "runtime-1-start.json"; terminal_path = folder / "runtime-1-exit.json"
    start, terminal = read(start_path), read(terminal_path)
    for row in (start, terminal):
        require(row["runId"] == run_id and row["parentRunId"] == prep["parentRunId"] and row["kind"] == prep["kind"]
                and type(row["index"]) is int and row["index"] == index and row["pid"] > 0 and row["coordinatorPid"] > 0
                and row["arguments"] == arguments and Path(row["candidate"]) == candidate and Path(row["output"]) == output
                and row["compiler"] == context["compiler"] and row["executedAssemblySha256"] == sha(assembly)
                and row["preparationSha256"] == sha(root / ".local/evidence" / run_id / "window-preparation.json")
                and row["runtimeContextSha256"] == sha(context_path)
                and row["runner"] == reference(Path(__file__).with_name("run-direct-window.ps1"))
                and row["readinessSeconds"] == 30 and row["observationSeconds"] == 300
                and row["hostInjectsInput"] is False and row["desktopReview"] == "PENDING_SEPARATE_REVIEW"
                and row["AFComplete"] is False, "Actual original window invocation or conditions differ")
    require(terminal["state"] == "PROCESS_EXIT0_PENDING_INDEPENDENT_TRACE_AUDIT_AND_DESKTOP_REVIEW"
            and terminal["exitCode"] == 0 and terminal["pid"] == start["pid"] and terminal["elapsedMs"] >= 0,
            "Original case lacks successful actual terminal")
    for name, key in (("runtime-1.log", "stdoutSha256"), ("runtime-1-stderr.log", "stderrSha256")):
        require(sha(folder / name) == terminal[key], "Actual window log changed")
    lease_path = folder / "sdk-return.json"; lease = read(lease_path)
    grant = root / ".local/sdk-coordination/analytic-owner-direct-g-grant.json"
    require(sha(lease_path) == start["sdkReturnSha256"] == terminal["sdkReturnSha256"]
            and lease["rootRunId"] == run_id and "Window" in lease["rootStages"]
            and lease["state"] == "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE"
            and lease["grantId"] == read(grant)["id"] and lease["originalGrantSha256"] == sha(grant)
            and lease["sdkWillStartBuildNativeDesktop"] is False and lease["requireExplicitReturnBeforeSdkResume"] is True,
            "Exact new Window return does not cover this case")
    binding_path = folder / "runtime-1-loaded-native.json"; binding = read(binding_path)
    require(Path(terminal["native"]) == binding_path and binding["pid"] == start["pid"]
            and binding["native"] == binding["modules"], "Actual native observation belongs to another window process")
    result_path = output / "result.json"; result = read(result_path)
    saved = check_result(result, prep["kind"], intent, output, candidate, context["sdk"])
    require(saved.stat().st_size > 0 and sha(saved) == result["sha256"] and (output / "bindings.log").stat().st_size == 0,
            "Original saved-document hash or empty bindings condition differs")
    audit_payload(candidate, context["sdk"]["managed"], context["sdk"]["native"], binding)
    audit_payload(candidate, context["sdk"]["managed"], context["sdk"]["native"], dict(observed=62, modules=result["native"]))
    return dict(schema=1, state="ORIGINAL_ORDERED_WINDOW_CASE_TRACE_DOCUMENT_NATIVE62_VERIFIED_DESKTOP_REVIEW_PENDING",
        runId=run_id, kind=prep["kind"], index=index, intent=intent, parentRunId=prep["parentRunId"],
        context=reference(context_path), host=context["hostProof"], terminal=reference(terminal_path), result=reference(result_path),
        native=reference(binding_path), savedDocument=reference(saved), originalControlStatesAnd30_300sRetained=True,
        assetsRemaining=0, desktopReview="PENDING_ACTUAL_RETURNED_MODAL_INPUT_AND_IMAGE_EVIDENCE",
        physicalInputOrScanoutClaimed=False, performanceAcceptance=False, oldArtifactsAccessed=False, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", required=True); parser.add_argument("--index", required=True, type=int)
    parser.add_argument("--save", action="store_true"); args = parser.parse_args()
    result = audit(ROOT, args.run_id, args.index)
    if args.save:
        folder = ROOT / ".local/evidence" / args.run_id / "independent-audits"
        folder.mkdir(exist_ok=True)
        save_new(folder / ("case-" + str(args.index).zfill(2) + "-" + uuid.uuid4().hex + ".json"), result)
    print(__import__("json").dumps(result))
