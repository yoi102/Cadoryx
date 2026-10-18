"""Independently audit a completed physical-G current54 candidate before follow-ups.

Reads actual stage logs/TRX/payloads; no native loads, compiler, model requests,
desktop input, cache enumeration or old-artifacts alias access. Missing terminal
evidence is an incomplete candidate, never a reason to restart a live job.
"""
from __future__ import annotations

import argparse
from collections import Counter
import json
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

from prepare_direct_candidate import ROOT, read, require, sha, reference, verify
sys.path.insert(0, str(ROOT / "tools/ArtifactRetention"))
from artifact_storage import require_artifact_storage, _ordinary_ancestors

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def audit_trx(path, discovered, deferred):
    discovered, deferred = Counter(discovered), set(deferred)
    require(len(deferred) == 24 and all(discovered[name] == 1 for name in deferred),
            "Exactly the original24 must occur once in actual discovery")
    expected = discovered.copy()
    for name in deferred:
        del expected[name]
    tree = ET.parse(path)
    rows = tree.findall(".//t:UnitTestResult", NS)
    require(rows and all(row.attrib.get("outcome") == "Passed" for row in rows),
            "Every executed nondeferred result must pass")
    require(Counter(row.attrib["testName"] for row in rows) == expected,
            "TRX name multiplicities differ from actual discovery minus original24")
    require(len({row.attrib["testId"] for row in rows}) == len(rows), "Repeated TRX test identities")
    counters = tree.find(".//t:Counters", NS)
    require(counters is not None, "TRX counters missing")
    count = sum(expected.values())
    require(all(int(counters.attrib.get(key, -1)) == count for key in ("total", "executed", "passed"))
            and all(int(counters.attrib.get(key, -1)) == 0 for key in ("failed", "notExecuted", "error", "aborted")),
            "TRX counters indicate incomplete/skipped/failed execution")
    summary = tree.find(".//t:ResultSummary", NS)
    require(summary is not None and summary.attrib.get("outcome") == "Completed", "TRX terminal is not Completed")
    return count


def audit_disk_payload(directory, managed, native):
    directory = Path(directory)
    require(len(managed) == 13 and len(native) == 62 and "OcctSharp.Native.dll" in native,
            "This exact91 gate requires the complete retained13/62, not a loaded subset")
    for folder, expected, pattern in ((directory, managed, "OcctSharp*.dll"), (directory / "occt", native, "*.dll")):
        _ordinary_ancestors(folder)
        files = list(folder.glob(pattern))
        require(len(files) == len(expected) and {file.name for file in files} == set(expected), "Disk SDK closure differs")
        for file in files:
            _ordinary_ancestors(file)
            require(sha(file) == expected[file.name], "Disk SDK DLL bytes changed: " + file.name)


def audit_payload(directory, managed, native, observed):
    directory = Path(directory)
    audit_disk_payload(directory, managed, native)
    require(observed["observed"] == 62 and len(observed["modules"]) == 62,
            "Full runtime requires all actually observed native modules")
    modules = observed["modules"]
    require(len({row["name"].casefold() for row in modules}) == 62 and {row["name"] for row in modules} == set(native),
            "Actual module inventory differs")
    for row in modules:
        path = Path(row["path"])
        _ordinary_ancestors(path)
        require(path == directory / "occt" / row["name"] and sha(path) == row["sha256"] == native[row["name"]],
                "Actual native module escaped its candidate or changed bytes")


def audit(root, run_id):
    storage = require_artifact_storage(root, direct_physical=True)
    verify(root, run_id)
    evidence = root / ".local/evidence" / run_id
    prep_path = evidence / "preparation.json"
    prep = read(prep_path)
    require(prep["sdk"]["counts"] == dict(packages=14, managed=13, native=62), "Exact91 recovery scope changed")
    source, build = Path(prep["source"]), Path(prep["build"])
    require(source == storage.cache / "inputs" / run_id / "source" and build == storage.cache / "runs" / run_id / "build",
            "Unexpected candidate physical paths")
    # Pin actual compiler qualification, not a dotnet executable found on PATH.
    qualification = read(storage.cache / "persistent/toolchains/dotnet10-401/qualification.json")
    require(qualification["state"] == "OFFICIAL_STABLE_SDK_ARCHIVE_SHA512_VERIFIED_ISOLATED_INSTALL"
            and qualification["version"] == "10.0.401" and sha(qualification["dotnet"]) == qualification["dotnetSha256"],
            "Fixed compiler qualification changed")
    labels = {
        "Build": ["restore-locked", "core-build-Release", "all54-build-Release", "core-build-Debug", "all54-build-Debug"],
        "Discover": ["discovery-Release", "discovery-Debug"],
        "FullRegression": ["full-Release", "full-Debug"],
    }
    terminals = []
    for stage, expected_labels in labels.items():
        folder = evidence / stage
        require(not (folder / "failure.json").exists(), "A failed stage is retained: " + stage)
        path = folder / "summary.json"
        require(path.is_file(), "Candidate is not terminal; missing " + stage + " summary. Keep polling its existing job.")
        terminal = read(path)
        require(terminal["runId"] == run_id and terminal["mode"] == stage and
                terminal["preparationSha256"] == sha(prep_path) and
                terminal["compiler"]["version"] == "10.0.401" and
                Path(terminal["compiler"]["path"]) == Path(qualification["dotnet"]) and
                terminal["compiler"]["sha256"] == qualification["dotnetSha256"], "Stage/compilation identity differs")
        commands = terminal["commands"]
        require(Counter(row["label"] for row in commands) == Counter(expected_labels), "Incomplete actual command scope")
        for row in commands:
            require(row["exitCode"] == 0, "Actual command failed")
            for key in ("stdout", "stderr"):
                file = Path(row[key])
                storage.reference(file)
                require(file.parent == folder and sha(file) == row[key + "Sha256"], "Actual log path/hash changed")
            if "build" in row["label"]:
                text = Path(row["stdout"]).read_text(encoding="utf-8-sig")
                require("Build succeeded." in text and "0 Warning(s)" in text and "0 Error(s)" in text,
                        "Full builds require zero warnings/errors")
            start = read(folder / (row["label"] + "-start.json"))
            end = read(folder / (row["label"] + "-exit.json"))
            require(start["pid"] > 0 and start["coordinatorPid"] > 0 and end == row,
                    "Actual process/exit receipt differs from stage summary")
        terminals.append(reference(path))
    policy = read(root / "capability-evidence/diagnostics/af1081-local86/step24-user-deferral.json")
    require(policy["state"] == "USER_DEFERRED_EXACT_24_KNOWN_STRICT_STEP_FAILURES_NOT_PASSED"
            and policy["deferredCount"] == 24, "Original user deferral policy changed")
    deferred = policy["exactTestNames"]
    configurations = []
    first_names = None
    for config in ("Release", "Debug"):
        discovery_path = evidence / "Discover" / (config + ".json")
        discovery = read(discovery_path)
        names = Counter(discovery["discoveredNames"])
        require(names and (first_names is None or names == first_names), "Actual configuration discoveries differ")
        first_names = names
        tests, app = Path(discovery["testDirectory"]), Path(discovery["appDirectory"])
        for directory in (tests, app):
            storage.reference(directory, artifacts_only=True)
            require(directory.is_relative_to(build / "bin"), "Candidate payload escapes its registered build")
        require(sha(tests / "Cadoryx.Tests.dll") == discovery["assemblySha256"], "Discovered test assembly changed")
        trx = evidence / "FullRegression" / config / "runtime.trx"
        passed = audit_trx(trx, discovery["discoveredNames"], deferred)
        require(discovery["expectedExecuted"] == passed and discovery["deferredNotExecuted"] == 24,
                "Executed count changed from discovery")
        native_path = evidence / "FullRegression" / ("full-" + config + "-actual-native.json")
        observed = read(native_path)
        audit_payload(tests, prep["sdk"]["managed"], prep["sdk"]["native"], observed)
        audit_disk_payload(app, prep["sdk"]["managed"], prep["sdk"]["native"])
        shared = [file for file in app.glob("Cadoryx*.dll") if (tests / file.name).is_file()]
        require(len(shared) >= 16 and all(sha(file) == sha(tests / file.name) for file in shared),
                "Full shared production app/test DLL set differs")
        configurations.append(dict(configuration=config, discovered=sum(names.values()), passed=passed, failed=0, skipped=0,
            originalUserDeferredNotExecuted=24, trx=reference(trx), discovery=reference(discovery_path),
            actualNative=reference(native_path), actualNativeCount=62, sharedProductionDlls=len(shared),
            appDiskSdkClosureMatched=True, appNativeProcessObserved=False,
            testDirectory=str(tests), appDirectory=str(app)))
    return dict(schema=1, state="DIRECT_CURRENT54_FIXED401_FULL_NONDEFERRED_BOTH_VERIFIED_NOT_AF_COMPLETE", runId=run_id,
        preparation=reference(prep_path), sourceFiles=len(prep["rootSource"]), projects=54, source=str(source), build=str(build),
        packageVersion=read(source / "Cadoryx.wpf/runtime-baseline.json")["occtSharpPackage"], compiler="10.0.401", stageTerminals=terminals, configurations=configurations,
        originalPromptsAssertionsBudgetsPreserved=True, exact24DeferredNotPassed=True,
        oldArtifactsAccessed=False, windowModelPerformanceExchangeNotAccepted=True, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--save", action="store_true", help="Save one new verification only after all real evidence passes")
    args = parser.parse_args()
    # Use the preparation entry's ID validation before any derived path read.
    import re
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", args.run_id) is not None, "Invalid run ID")
    result = audit(ROOT, args.run_id)
    if args.save:
        path = ROOT / ".local/evidence" / args.run_id / "full-verification.json"
        with path.open("x", encoding="utf-8") as stream:
            json.dump(result, stream, indent=2, ensure_ascii=False); stream.write("\n")
    print(json.dumps(result, indent=2))
