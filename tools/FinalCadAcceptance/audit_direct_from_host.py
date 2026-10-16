"""Independently check both physical-G From36 host builds; never certify window runtime."""
from __future__ import annotations

import argparse
from collections import Counter
from pathlib import Path
import re

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import ordinary_files, valid_id, verify_frozen_payload
from prepare_direct_from_host import verify
from audit_direct_hosts import verify_host_payload

PROJECTS = {"from-window36": "WindowHost.csproj"}
from audit_direct_candidate import audit as audit_parent, audit_disk_payload


def audit(root, run_id):
    valid_id(run_id)
    prep = verify(root, run_id)
    e = root / ".local/evidence" / run_id
    stage = e / "HostBuild"
    require(not (stage / "failure.json").exists(), "Original host build failed")
    summary_path = stage / "summary.json"
    summary = read(summary_path)
    require(summary["runId"] == run_id and summary["parentRunId"] == prep["parentRunId"]
            and summary["preparationSha256"] == sha(e / "from-host-preparation.json")
            and summary["windowStarted"] is False and summary["AFComplete"] is False, "Host terminal identity differs")
    parent = audit_parent(root, prep["parentRunId"])
    require(read(stage / "parent-audit.json") == parent, "Both real parent full regressions differ")
    lease_path = stage / "sdk-return.json"
    lease = read(lease_path); grant = root / ".local/sdk-coordination/analytic-owner-direct-g-grant.json"
    require(sha(lease_path) == summary["sdkReturnSha256"] and lease["rootRunId"] == run_id
            and lease["state"] == "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE"
            and lease["grantId"] == read(grant)["id"] and lease["originalGrantSha256"] == sha(grant)
            and "HostBuild" in lease["rootStages"] and lease["sdkWillStartBuildNativeDesktop"] is False
            and lease["requireExplicitReturnBeforeSdkResume"] is True, "Fresh exact HostBuild lease differs")
    compiler = summary["compiler"]
    require(compiler["version"] == "10.0.401" and sha(Path(compiler["path"])) == compiler["sha256"]
            and compiler == read(root / ".local/evidence" / prep["parentRunId"] / "Build/summary.json")["compiler"], "Fixed401 compiler differs")
    runner = Path(__file__).with_name("build-direct-from-host.ps1")
    require(summary["runner"] == reference(runner), "Executed host builder bytes changed")
    expected = [label + suffix for label in PROJECTS for suffix in ("-restore", "-locked-restore", "-publish-Release", "-publish-Debug")]
    require(Counter(row["label"] for row in summary["commands"]) == Counter(expected), "Incomplete host command scope")
    for row in summary["commands"]:
        require(row["exitCode"] == 0 and row == read(stage / (row["label"] + "-exit.json")), "Host command lacks terminal0")
        start = read(stage / (row["label"] + "-start.json"))
        require(start["pid"] > 0 and start["coordinatorPid"] > 0, "Host command process receipt missing")
        for key in ("stdout", "stderr"):
            file = Path(row[key])
            require(file.parent == stage and sha(file) == row[key + "Sha256"], "Actual host log drifted")
            require(not re.search(r"\b(?:warning|error)\s+(?:[A-Z]+\d+|:)", file.read_text(encoding="utf-8-sig"), re.I), "Host command warned or failed")
    require(Counter((row["label"], row["configuration"]) for row in summary["hosts"]) ==
            Counter((label, config) for label in PROJECTS for config in ("Release", "Debug")), "Exactly both From36 host builds required")
    sdk = read(root / ".local/evidence" / prep["parentRunId"] / "preparation.json")["sdk"]
    hosts = []
    for row in summary["hosts"]:
        config = next(item for item in prep["configurations"] if item["configuration"] == row["configuration"])
        output = Path(prep["build"]) / "hosts" / row["label"] / row["configuration"]
        project = Path(prep["source"]) / PROJECTS[row["label"]]
        require(Path(row["output"]) == output and Path(row["candidate"]) == Path(config["app"]) and Path(row["project"]) == project,
                "Host build paths escaped owned source/output or parent")
        require(Path(row["lock"]["path"]) == project.parent / "packages.lock.json" and sha(Path(row["lock"]["path"])) == row["lock"]["sha256"], "Locked restore input changed")
        invocation = read(stage / (row["label"] + "-publish-" + row["configuration"] + "-start.json"))["arguments"]
        require(invocation[:2] == ["publish", str(project)] and "--no-restore" in invocation
                and "-p:CandidatePayload=" + config["app"] in invocation
                and invocation[invocation.index("-o") + 1] == str(output)
                and invocation[invocation.index("--artifacts-path") + 1] == prep["build"], "Actual publish invocation differs")
        verify_host_payload("d6-window36", output, Path(config["app"]), sdk["managed"], sdk["native"])
        verify_frozen_payload(output, row["payload"])
        payload = [dict(name=file.relative_to(output).as_posix(), sha256=sha(file)) for file in ordinary_files(output)]
        hosts.append(dict(row, payload=payload))
    return dict(schema=1, state="DIRECT_BOTH_FROM36_HOST_BUILDS_FIXED401_EXACT_PRODUCTION_PAYLOAD_ONLY_NOT_RUNTIME", runId=run_id,
        parentRunId=prep["parentRunId"], preparation=reference(e / "from-host-preparation.json"), terminal=reference(summary_path), hosts=hosts,
        readinessSeconds=30, deadlineSeconds=300, originalOrderedFromCases=36, originalD6MatrixUnchanged=True,
        runtimeGates="Fresh Window return, original36 actual control trace and image/desktop review remain required",
        windowStarted=False, oldArtifactsAccessed=False, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--save", action="store_true")
    args = parser.parse_args()
    result = audit(ROOT, args.run_id)
    if args.save:
        save_new(ROOT / ".local/evidence" / args.run_id / "from-host-build-verification.json", result)
    print(__import__("json").dumps(result))
