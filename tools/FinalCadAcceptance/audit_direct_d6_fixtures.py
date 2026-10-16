"""Audit unchanged original D6 writer builds and newly generated current files.

Generated archives have new identities. They never become recovered old bytes,
window acceptance, or a substitute for the original ordered36 control matrix.
"""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re
import zipfile

from prepare_direct_candidate import ROOT, read, require, reference, save_new, sha
from prepare_direct_hosts import ordinary_files, verify_frozen_payload
from prepare_direct_d6_fixtures import HISTORY, MATRIX, check_matrix, valid_id, verify
from audit_direct_candidate import audit as audit_parent, audit_disk_payload, audit_payload


def stage(root, prep, mode, labels):
    e = root / ".local/evidence" / prep["runId"] / mode
    require(not (e / "failure.json").exists(), "Original fixture stage failed: " + mode)
    s = read(e / "summary.json")
    require(s["schema"] == 1 and s["runId"] == prep["runId"] and s["mode"] == mode
            and s["parentRunId"] == prep["parentRunId"] and s["windowStarted"] is False
            and s["originalArchiveBytesRecovered"] is False and s["AFComplete"] is False
            and s["preparationSha256"] == sha(e.parent / "fixture-source-preparation.json"), "Fixture terminal identity differs")
    require(read(e / "parent-audit.json") == audit_parent(root, prep["parentRunId"]), "Both actual parent full regressions differ")
    compiler = read(root / ".local/evidence" / prep["parentRunId"] / "Build/summary.json")["compiler"]
    require(s["compiler"] == compiler and compiler["version"] == "10.0.401"
            and sha(Path(compiler["path"])) == compiler["sha256"], "Fixed401 fixture compiler differs")
    require(s["runner"] == reference(Path(__file__).with_name("run-direct-d6-fixtures.ps1")), "Executed fixture runner changed")
    lease_path = e / "sdk-return.json"; lease = read(lease_path)
    grant = root / ".local/sdk-coordination/analytic-owner-direct-g-grant.json"
    require(sha(lease_path) == s["sdkReturnSha256"] and lease["rootRunId"] == prep["runId"]
            and lease["state"] == "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE"
            and lease["grantId"] == read(grant)["id"] and lease["originalGrantSha256"] == sha(grant)
            and mode in lease["rootStages"] and lease["sdkWillStartBuildNativeDesktop"] is False
            and lease["requireExplicitReturnBeforeSdkResume"] is True, "Actual fixture run/stage lease differs")
    require(Counter(row["label"] for row in s["commands"]) == Counter(labels), "Incomplete actual fixture command scope")
    for row in s["commands"]:
        require(row["exitCode"] == 0 and row == read(e / (row["label"] + "-exit.json")), "Fixture command not terminal0")
        start = read(e / (row["label"] + "-start.json"))
        require(start["pid"] > 0 and start["coordinatorPid"] > 0, "Actual fixture process receipt missing")
        for key in ("stdout", "stderr"):
            log = Path(row[key])
            require(log.parent == e and sha(log) == row[key + "Sha256"], "Fixture command log changed")
            if mode == "FixtureBuild":
                require(not re.search(r"\b(?:warning|error)\s+(?:[A-Z]+\d+|:)", log.read_text(encoding="utf-8-sig"), re.I), "Fixture restore/build warned or failed")
    return s


def audit_build(root, run_id):
    prep = verify(root, valid_id(run_id))
    s = stage(root, prep, "FixtureBuild", ["restore", "locked-restore", "publish-Release", "publish-Debug"])
    require(len(s["outputs"]) == 2 and {row["configuration"] for row in s["outputs"]} == {"Release", "Debug"}, "Both fixture producer builds required")
    sdk = read(root / ".local/evidence" / prep["parentRunId"] / "preparation.json")["sdk"]
    outputs = []
    for row in s["outputs"]:
        app = Path(next(c for c in prep["configurations"] if c["configuration"] == row["configuration"])["app"])
        output = Path(prep["build"]) / "producer" / row["configuration"]
        require(Path(row["output"]) == output and Path(row["candidate"]) == app, "Fixture producer escaped owned app/output paths")
        files = ordinary_files(output)
        require((output / "FixtureWriter.dll").is_file(), "Original fixture producer assembly missing")
        verify_frozen_payload(output, row["payload"])
        require(sha(output / "FixtureWriter.dll") == row["assemblySha256"], "Built original fixture producer assembly changed")
        production = list(app.glob("Cadoryx.*.dll"))
        require(len(production) == 19 and all((output / file.name).is_file() and sha(file) == sha(output / file.name) for file in production), "All original19 production references must match")
        audit_disk_payload(output, sdk["managed"], sdk["native"])
        require(Path(row["lock"]["path"]) == Path(prep["source"]) / "packages.lock.json"
                and sha(Path(row["lock"]["path"])) == row["lock"]["sha256"], "Producer restore lock drifted")
        args = read(root / ".local/evidence" / run_id / "FixtureBuild" / ("publish-" + row["configuration"] + "-start.json"))["arguments"]
        require(args[:2] == ["publish", str(Path(prep["source"]) / "FixtureWriter.csproj")]
                and "--no-restore" in args and "-p:CandidatePayload=" + str(app) in args
                and args[args.index("-o") + 1] == str(output)
                and args[args.index("--artifacts-path") + 1] == prep["build"], "Actual producer publish arguments differ")
        outputs.append(dict(row, payload=[dict(name=p.relative_to(output).as_posix(), sha256=sha(p)) for p in files]))
    return dict(schema=1, state="ORIGINAL_D6_WRITER_BOTH_FIXED401_BUILDS_VERIFIED_NOT_GENERATED", runId=run_id,
                preparation=reference(root / ".local/evidence" / run_id / "fixture-source-preparation.json"),
                terminal=reference(root / ".local/evidence" / run_id / "FixtureBuild/summary.json"), outputs=outputs,
                originalArchiveBytesRecovered=False, modelsGenerated=False, windowStarted=False, AFComplete=False)


def check_rows(result, historical):
    expected = {row["fixture"]["label"]: row["fixture"] for row in historical["archives"]}
    rows = result["rows"]
    require(len(rows) == len(expected) == 6 and {row["label"] for row in rows} == set(expected), "All original six distinct fixtures required")
    require(result["state"] == "SIX_EXACT_D6_WINDOW_FIXTURES_CREATED_REOPENED_PENDING_INDEPENDENT_AUDIT"
            and type(result["assetsRemaining"]) is int and result["assetsRemaining"] == 0 and result["desktopInputStarted"] is False
            and result["actualWpfWindowAcceptance"] is False and result["performanceAcceptance"] is False
            and result["productionApplied"] is False, "Original fixture generation/lifetime outcome differs")
    for row in rows:
        original = expected[row["label"]]
        require(all(row[name] == original[name] for name in ("kind", "negative", "frame", "side", "branch", "capability", "expectedVolumeMm3")),
                "Original fixture intent/analytic volume changed")
        require(all(row[name] is True for name in ("originalBodiesPreserved", "seedAssetNotAuthored", "savedReopened")), "Original native/reopen checks incomplete")
    return rows


def check_archive(file, row):
    require(sha(file) == row["sha256"], "Newly generated fixture bytes changed")
    with zipfile.ZipFile(file) as z:
        require(len(z.namelist()) == len(set(z.namelist())), "Duplicate archive members")
        manifest = json.loads(z.read("manifest.json"))
        require(manifest["documentId"]["value"] == row["documentId"]["Value"]
                and "cadoryx.finite-surface-new-body.1" in manifest["requiredCapabilities"], "Generated archive document/capability differs")
        sections = manifest["sections"]
        require(sections and len({s["path"] for s in sections}) == len(sections), "Unique complete archive sections required")
        for section in sections:
            data = z.read(section["path"])
            require(len(data) == section["length"] and hashlib.sha256(data).hexdigest() == section["sha256"], "Generated archive section length/hash differs")
        return manifest


def audit_runtime(root, run_id):
    built = audit_build(root, run_id); prep = verify(root, run_id)
    s = stage(root, prep, "FixtureRun", ["generate-six"])
    generated = Path(prep["source"]).parent / "generated-fixtures"
    require(Path(s["generated"]) == generated, "Generated models escaped persistent G inputs")
    files = ordinary_files(generated)
    result_path = generated / "result.json"; result = read(result_path)
    rows = check_rows(result, read(root / HISTORY))
    require({file.name for file in files} == {row["label"] + ".cadoryx" for row in rows} | {"result.json"}
            and len(files) == 7, "Complete six generated models/result set differs")
    output = Path(prep["build"]) / "producer/Release"
    sdk = read(root / ".local/evidence" / prep["parentRunId"] / "preparation.json")["sdk"]
    native_path = root / ".local/evidence" / run_id / "FixtureRun/actual-native.json"
    observation = read(native_path); audit_payload(output, sdk["managed"], sdk["native"], observation)
    own_native = dict(observed=len(result["native"]), modules=result["native"])
    audit_payload(output, sdk["managed"], sdk["native"], own_native)
    start_path = root / ".local/evidence" / run_id / "FixtureRun/generate-six-start.json"
    start = read(start_path)
    release = next(row for row in built["outputs"] if row["configuration"] == "Release")
    require(start["pid"] == observation["pid"] and start["arguments"] == [str(output / "FixtureWriter.dll"), str(generated)]
            and start["executedAssemblySha256"] == release["assemblySha256"] == sha(output / "FixtureWriter.dll"), "Actual fixture generator process/arguments/built assembly differ")
    archives = []
    for row in rows:
        file = generated / (row["label"] + ".cadoryx")
        require(Path(row["path"]) == file, "Fixture row escaped its owned generated folder")
        archives.append(dict(fixture=row, manifest=check_archive(file, row)))
    matrix = read(root / MATRIX)["matrix"]; check_matrix(matrix)
    by_label = {row["label"]: row for row in rows}
    bound = [dict(index=i, phase=row["phase"], language=row["language"], label=row["label"], route=row["route"],
                  originalFixture=row["fixture"], fixture=reference(generated / (by_label[row["label"]]["label"] + ".cadoryx")))
             for i, row in enumerate(matrix)]
    return dict(schema=1, state="ORIGINAL_WRITER_NEW_CURRENT_D6_FIXTURE6_AND_ORDERED36_BOUND_NATIVE62_VERIFIED_NOT_WINDOW", runId=run_id,
        build=built, terminal=reference(root / ".local/evidence" / run_id / "FixtureRun/summary.json"), result=reference(result_path),
        native=reference(native_path), actualNativeCount=62, archives=archives, matrix=bound, originalOrdered36Retained=True,
        originalSourceUnchanged=True, originalArchiveBytesRecovered=False, assetsRemaining=0, windowStarted=False,
        readinessSeconds=30, windowDeadlineSeconds=300, oldArtifactsAccessed=False, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("build", "runtime")); parser.add_argument("--run-id", required=True)
    parser.add_argument("--save", action="store_true"); args = parser.parse_args()
    valid_id(args.run_id)
    result = audit_build(ROOT, args.run_id) if args.mode == "build" else audit_runtime(ROOT, args.run_id)
    if args.save:
        save_new(ROOT / ".local/evidence" / args.run_id / ("fixture-build-verification.json" if args.mode == "build" else "fixture-runtime-verification.json"), result)
    print(json.dumps(result))
