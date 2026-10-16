"""Recheck actual recovery runtime and execute every original assertion.

Each invocation uses a fresh original-auditor output. Existing evidence is never
deleted to rerun the old auditor's 'output does not exist' assertion.
"""
from __future__ import annotations

import argparse
import os
from pathlib import Path
import subprocess
import sys
import uuid

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import ordinary_files, valid_id
from prepare_direct_recovery import AUDITORS, LABELS, accepted_application, verify
from audit_direct_candidate import audit_payload


def preflight_result_paths(result, output, candidate, sdk):
    """Reject foreign paths before the preserved auditor can stat/resolve them."""
    require(isinstance(result.get("cases"), list), "Actual recovery cases missing")
    for row in result["cases"]:
        name = row["name"]
        require(isinstance(name, str) and name not in ("", ".", "..") and Path(name).name == name
                and "/" not in name and "\\" not in name and ":" not in name, "Recovery case name escaped output")
        for image in row["images"]:
            path = Path(image["path"])
            require(path.is_absolute() and path.is_relative_to(output)
                    and ".." not in path.relative_to(output).parts, "Recovery image escaped owned runtime output")
    for row in result.get("native", []):
        require(row["name"] in sdk["native"] and Path(row["path"]) == candidate / "occt" / row["name"]
                and row["sha256"] == sdk["native"][row["name"]], "Result native record escaped actual candidate")


def audit_label(root, run_id, label):
    prep = verify(root, valid_id(run_id))
    require(label in LABELS, "Unknown original recovery label")
    folder = root / ".local/evidence" / run_id / label
    output = folder / "runtime-1"; ordinary_files(output)
    app, full, fixture, host_path, _ = accepted_application(root, run_id, label)
    parent = read(root / ".local/evidence" / prep["parentRunId"] / "preparation.json")
    sdk = parent["sdk"]
    context = read(folder / "runtime-context.json")
    candidate = Path(fixture["candidate"] if label == "recovery24" else app["candidate"])
    compiler = read(root / ".local/evidence" / prep["parentRunId"] / "Build/summary.json")["compiler"]
    hook = str(Path(fixture["candidate"]) / "MainStatusRecovery.dll") if label == "main-status36" else None
    require(context["runId"] == run_id and context["label"] == label and context["parentRunId"] == prep["parentRunId"]
            and context["hostRunId"] == prep["hostRunId"] and Path(context["candidate"]) == candidate
            and context["compiler"] == compiler and context["sdk"] == sdk and context["hook"] == hook
            and context["full"] == full and context["hostProof"] == reference(host_path), "Executed recovery context differs")
    terminal_path = folder / "runtime-1-exit.json"; terminal = read(terminal_path)
    start_path = folder / "runtime-1-start.json"; start = read(start_path)
    assembly = candidate / ("WpfAutoRecoveryConsumer.dll" if label == "recovery24" else "Cadoryx.wpf.dll")
    arguments = [str(assembly)] + (["--a5-recovery-status-smoke"] if label == "main-status36" else []) + [str(output)]
    for row in (terminal, start):
        require(row["runId"] == run_id and row["label"] == label and row["parentRunId"] == prep["parentRunId"]
                and row["hostRunId"] == prep["hostRunId"] and row["pid"] > 0 and row["coordinatorPid"] > 0
                and row["arguments"] == arguments and Path(row["candidate"]) == candidate and Path(row["output"]) == output
                and row["compiler"] == compiler and row["executedAssemblySha256"] == sha(assembly)
                and row["startupHook"] == (reference(Path(hook)) if hook else None)
                and row["preparationSha256"] == sha(root / ".local/evidence" / run_id / "recovery-preparation.json")
                and row["runtimeContextSha256"] == sha(folder / "runtime-context.json")
                and row["runner"] == reference(Path(__file__).with_name("run-direct-recovery.ps1"))
                and row["readinessSecondsEach"] == 30 and row["observationDeadlineSeconds"] == 900
                and row["desktopInputStarted"] is False and row["productionApplied"] is False and row["AFComplete"] is False,
                "Actual recovery invocation or original conditions differ")
    require(terminal["state"] == "PROCESS_PASS_PENDING_INDEPENDENT_AUDIT_AND_IMAGE_REVIEW"
            and terminal["exitCode"] == 0 and terminal["pid"] == start["pid"] and terminal["elapsedMs"] >= 0,
            "Original recovery did not pass within deadline")
    for name, key in (("runtime-1.log", "stdoutSha256"), ("runtime-1-stderr.log", "stderrSha256")):
        require(sha(folder / name) == terminal[key], "Actual recovery log changed")
    lease_path = folder / "sdk-return.json"; lease = read(lease_path)
    grant_path = root / ".local/sdk-coordination/analytic-owner-direct-g-grant.json"
    require(sha(lease_path) == terminal["sdkReturnSha256"] == start["sdkReturnSha256"]
            and lease["rootRunId"] == run_id and "Recovery" in lease["rootStages"]
            and lease["state"] == "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE"
            and lease["grantId"] == read(grant_path)["id"] and lease["originalGrantSha256"] == sha(grant_path)
            and lease["sdkWillStartBuildNativeDesktop"] is False and lease["requireExplicitReturnBeforeSdkResume"] is True,
            "Actual fresh Recovery lease differs")
    binding_path = folder / "runtime-1-loaded-native.json"; binding = read(binding_path)
    require(Path(terminal["native"]) == binding_path and binding["pid"] == start["pid"]
            and binding["native"] == binding["modules"], "Recovery native observation belongs to another process")
    audit_payload(candidate, sdk["managed"], sdk["native"], binding)
    result = read(output / "result.json")
    preflight_result_paths(result, output, candidate, sdk)
    # All assertions in these projected scripts are AST-identical to the originals.
    # Only metadata import/output locations and historical display names change.
    audit_output = folder / "runtime-1-verification.json"
    if audit_output.exists():
        audit_output = root / ".local/evidence" / run_id / "independent-audits" / (label + "-" + uuid.uuid4().hex + ".json")
        audit_output.parent.mkdir(exist_ok=True)
    environment = dict(os.environ, CADORYX_DIRECT_RECOVERY_RUN_ID=run_id,
                       CADORYX_DIRECT_RECOVERY_AUDIT_OUTPUT=str(audit_output))
    completed = subprocess.run([sys.executable, "-B", str(Path(prep["source"]) / AUDITORS[label]), "1"],
                               env=environment, capture_output=True, text=True)
    require(completed.returncode == 0, "Preserved original recovery assertions failed: " + completed.stderr[-3000:])
    original_result = read(audit_output)
    if label == "recovery24":
        require(len(original_result["cases"]) == 24 and len(original_result["images"]) == 52
                and len(original_result["saves"]) == 48, "Original24/52/48 scope differs")
    else:
        require(original_result["passed"] == 36 and original_result["failed"] == 0
                and len(original_result["frames"]) == 144, "Original36/144 scope differs")
    return dict(label=label, originalAssertionsUnchanged=True, terminal=reference(terminal_path),
        result=reference(output / "result.json"), native=reference(binding_path), originalAuditor=reference(audit_output),
        cases=24 if label == "recovery24" else 36, imageCount=52 if label == "recovery24" else 144,
        actualNative62Matched=True, directWholeImageReview="PENDING_SEPARATE_REVIEW", physicalInputOrScanoutClaimed=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", required=True); parser.add_argument("--label", choices=LABELS)
    parser.add_argument("--save", action="store_true"); args = parser.parse_args()
    cases = [audit_label(ROOT, args.run_id, label) for label in ([args.label] if args.label else LABELS)]
    result = dict(schema=1, state="DIRECT_ORIGINAL_RECOVERY_RUNTIME_ASSERTIONS_VERIFIED_WHOLE_IMAGE_REVIEW_PENDING",
                  runId=args.run_id, outcomes=cases, desktopInputStarted=False, physicalGpuRemoval=False,
                  actualAbsentOrInvalidContext="NOT_RUN", oldArtifactsAccessed=False, AFComplete=False)
    if args.save:
        name = "runtime-verification.json" if args.label is None else args.label + "-verification.json"
        save_new(ROOT / ".local/evidence" / args.run_id / name, result)
    print(__import__("json").dumps(result))
