"""Audit actual F protocol/agent focused results, never promote them to AF acceptance."""
from collections import Counter
from pathlib import Path
import argparse
import json
import re
import xml.etree.ElementTree as ET

from audit_direct_candidate import NS, audit_disk_payload, audit_payload
from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha, verify


def audit_focused_trx(path, names):
    expected = Counter(names)
    # xUnit truncates some long parameter displays to identical names. Keep
    # their exact multiplicities and independently require unique test IDs.
    require(expected, "Focused discovery is empty")
    tree = ET.parse(path)
    rows = tree.findall(".//t:UnitTestResult", NS)
    require(Counter(row.attrib["testName"] for row in rows) == expected, "Focused TRX multiplicities differ from actual discovery")
    require(len({row.attrib["testId"] for row in rows}) == len(rows), "Duplicate focused test identities")
    require(all(row.attrib.get("outcome") == "Passed" for row in rows), "Focused tests failed or skipped")
    counters = tree.find(".//t:Counters", NS)
    require(counters is not None and all(int(counters.attrib.get(key, -1)) == len(rows) for key in ("total", "executed", "passed"))
            and all(int(counters.attrib.get(key, -1)) == 0 for key in ("failed", "notExecuted", "error", "aborted")), "Incomplete focused counters")
    require(tree.find(".//t:ResultSummary", NS).attrib["outcome"] == "Completed", "Focused TRX not terminal")
    return len(rows)


def audit(root, run_id):
    verify(root, run_id)
    evidence = root / ".local/evidence" / run_id
    prep_path = evidence / "preparation.json"
    prep = read(prep_path)
    return_path = evidence / "sdk-return.json"
    returned = read(return_path)
    grant = root / ".local/sdk-coordination/analytic-owner-direct-g-grant.json"
    require(returned["state"] == "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE"
            and returned["rootRunId"] == run_id and returned["grantId"] == read(grant)["id"]
            and returned["originalGrantSha256"] == sha(grant) and set(returned["rootStages"]) == {"Build", "Focused"}
            and returned["sdkWillStartBuildNativeDesktop"] is False and returned["requireExplicitReturnBeforeSdkResume"] is True,
            "Fresh exact Build/Focused SDK return required")
    build, source = Path(prep["build"]), Path(prep["source"])
    classes_path = source / "tools/FinalCadAcceptance/feedback-focused-classes.json"
    classes = read(classes_path)
    require(len(classes) == len(set(classes)) == 20, "Frozen focused scope changed")
    require({"AgentToolRetryProtocolTests", "AgentFinalResponseBudgetTests", "LmStudioCompletionIntegrityTests"} <= set(classes), "Required F protocol checks missing")
    expected_filter = "|".join("FullyQualifiedName~Cadoryx.Tests." + name + "." for name in classes)
    qualification = read(build.parents[2] / "persistent/toolchains/dotnet10-401/qualification.json")
    terminals = []
    for stage, labels in {
        "Build": ["restore-locked", "core-build-Release", "all54-build-Release", "core-build-Debug", "all54-build-Debug"],
        "Focused": ["focused-discovery-Release", "focused-Release", "focused-discovery-Debug", "focused-Debug"],
    }.items():
        folder = evidence / stage
        require(not (folder / "failure.json").exists(), "Actual stage failed: " + stage)
        path = folder / "summary.json"
        terminal = read(path)
        require(terminal["runId"] == run_id and terminal["mode"] == stage and terminal["preparationSha256"] == sha(prep_path), "Stage identity differs")
        require(terminal["sdkReturnSha256"] == sha(return_path), "Actual stage SDK return differs")
        runner_name = "tools/FinalCadAcceptance/run-direct-candidate.ps1"
        expected_runner = next(row["sha256"] for row in prep["rootSource"] if row["path"] == runner_name)
        require(terminal["runtimeToolSource"] == [dict(path=str(root / runner_name), sha256=expected_runner)]
                and sha(source / runner_name) == expected_runner, "Actual runner differs from frozen source")
        compiler = terminal["compiler"]
        require(compiler["version"] == "10.0.401" and compiler["path"] == qualification["dotnet"]
                and compiler["sha256"] == qualification["dotnetSha256"] == sha(Path(compiler["path"])), "Fixed401 compiler differs")
        require(Counter(row["label"] for row in terminal["commands"]) == Counter(labels), "Incomplete actual stage command scope")
        for row in terminal["commands"]:
            require(row["exitCode"] == 0 and row == read(folder / (row["label"] + "-exit.json")), "Command not terminal0")
            start = read(folder / (row["label"] + "-start.json"))
            require(start["pid"] > 0 and start["coordinatorPid"] > 0, "Actual process receipt missing")
            for key in ("stdout", "stderr"):
                log = Path(row[key])
                require(log.parent == folder and sha(log) == row[key + "Sha256"], "Actual stage log changed")
            if "build" in row["label"]:
                text = Path(row["stdout"]).read_text(encoding="utf-8-sig")
                require(all(value in text for value in ("Build succeeded.", "0 Warning(s)", "0 Error(s)")), "Build warnings/errors")
        terminals.append(reference(path))
    configs = []
    first = None
    for config in ("Release", "Debug"):
        folder = evidence / "Focused"
        discovery_path = folder / (config + ".json")
        discovery = read(discovery_path)
        log = folder / ("focused-discovery-" + config + ".stdout.log")
        names = [line.strip() for line in log.read_text(encoding="utf-8-sig").splitlines()
                 if any(line.strip().startswith("Cadoryx.Tests." + name + ".") for name in classes)]
        require(discovery["classes"] == classes and discovery["filter"] == expected_filter
                and names == discovery["discoveredNames"] and (first is None or Counter(names) == first), "Actual focused discovery differs")
        require(all(any(name.startswith("Cadoryx.Tests." + cls + ".") for name in names) for cls in classes), "Focused class not discovered")
        first = Counter(names)
        start = read(folder / ("focused-" + config + "-start.json"))
        require("/TestCaseFilter:" + expected_filter in start["arguments"], "Actual invocation filter differs")
        tests, app = Path(discovery["testDirectory"]), Path(discovery["appDirectory"])
        require(tests.is_relative_to(build / "bin") and app.is_relative_to(build / "bin"), "Consumer escaped registered output")
        require(sha(tests / "Cadoryx.Tests.dll") == discovery["assemblySha256"], "Test assembly changed")
        for directory in (tests, app):
            audit_disk_payload(directory, prep["sdk"]["managed"], prep["sdk"]["native"])
        shared = [path for path in app.glob("Cadoryx*.dll") if (tests / path.name).is_file()]
        require(len(shared) >= 16 and set(discovery["sharedProductionDlls"]) == {path.name for path in shared}
                and all(sha(path) == sha(tests / path.name) for path in shared), "Shared app/test production DLLs differ")
        trx = folder / config / "runtime.trx"
        count = audit_focused_trx(trx, names)
        native = folder / ("focused-" + config + "-actual-native.json")
        require(native.is_file(), "Native focused consumers lack actual loaded-module evidence")
        audit_payload(tests, prep["sdk"]["managed"], prep["sdk"]["native"], read(native))
        configs.append(dict(configuration=config, passed=count, failed=0, skipped=0, trx=reference(trx),
                            discovery=reference(discovery_path), actualNative=reference(native), sharedProductionDlls=len(shared)))
    return dict(schema=1, state="DIRECT_FIXED401_FEEDBACK_FOCUSED_BOTH_VERIFIED_NOT_FULL_OR_MODEL_ACCEPTANCE", runId=run_id,
                sourceFiles=len(prep["rootSource"]), projects=54, preparation=reference(prep_path), stageTerminals=terminals,
                classes=reference(classes_path), sdkReturn=reference(return_path), configurations=configs, originalProviderReplayed=False,
                fullRegressionReplayed=False, oldArtifactsAccessed=False, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--save", action="store_true")
    args = parser.parse_args()
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", args.run_id), "Invalid run ID")
    result = audit(ROOT, args.run_id)
    if args.save:
        save_new(ROOT / ".local/evidence" / args.run_id / "focused-verification.json", result)
    print(json.dumps(result, ensure_ascii=False))
