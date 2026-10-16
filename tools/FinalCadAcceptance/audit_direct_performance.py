"""Audit current physical-G performance outcomes; never launch an application."""
from __future__ import annotations
import argparse
import json
import math
from pathlib import Path
import re
import struct

from audit_direct_candidate import audit as audit_parent, audit_payload, ROOT, read, require, sha, reference
from audit_direct_provider import audit as audit_provider

MODEL_HASH = "F3773A7F37BD0CB8E717E4BE6F1070A72E5C6E7B2F36F26F9501183DF8C4C68E"
IMAGE_HASH = "2E8022953A2D1D2118E6FBC4DDC8A964D7EEC1ACA8CA6B2AF055131595E63852"


def timing(value):
    require(type(value) in (int, float) and math.isfinite(value) and value >= 0, "Invalid actual timing")
    return value


def validate_report(report, route):
    require(report["sourceSha256"].upper() == MODEL_HASH and report["sourceBytes"] == 88258425
            and report["visibleInstances"] == 4964, "Fixed model identity differs")
    if route == "direct":
        require(len(report["lifecycle"]) == 20 and [c["cycle"] for c in report["lifecycle"]] == list(range(1, 21)),
                "All original20 ordered lifecycle cycles required")
        for cycle in report["lifecycle"]:
            require(all(cycle[key] == 1185 for key in ("primaryGeometry", "secondaryGeometry", "primarySources", "secondarySources"))
                    and cycle["primaryXdeContexts"] == cycle["secondaryXdeContexts"] == 1,
                    "Complete two-viewport geometry/source/context identity differs")
        complete, visible = timing(report["firstSubmitMs"]), timing(report["firstVisibleSubmitMs"])
        require(visible <= complete, "First visible timing exceeds complete scene")
        return dict(firstCompleteSubmitMs=complete, firstVisibleSubmitMs=visible,
                    inputServiceP95Ms=timing(report["inputServiceP95Ms"]), targetMs=6482,
                    targetMet=complete <= 6482, cycles=20)
    require(route == "open", "Unknown performance route")
    require(report["scene"]["VisibleInstances"] == 4964 and report["bodies"] == report["nativeGeometry"] == report["nativeSources"] == 1185
            and report["xdeContexts"] == 1, "Production open complete scene differs")
    visible, complete = timing(report["firstVisibleFromClickMs"]), timing(report["fullSceneFromClickMs"])
    require(visible <= complete, "First visible timing exceeds complete scene")
    return dict(firstVisibleFromClickMs=visible, fullSceneFromClickMs=complete,
                sceneCompleteMs=timing(report["scene"]["CompleteMs"]),
                workerKernelImportMs=timing(report["import"]["Worker"]["KernelImportMs"]))


def audit(root, run_id):
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", run_id) is not None, "Invalid run ID")
    folder = root / ".local/evidence" / run_id
    start_file = folder / "performance-start.json"
    start = read(start_file)
    parent_id, provider_id, route = start["parentRunId"], start["providerRunId"], start["route"]
    require(start["runId"] == run_id and route in ("direct", "open") and len({run_id, parent_id, provider_id}) == 3
            and all(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", i) for i in (parent_id, provider_id)), "Performance scope differs")
    parent, provider = audit_parent(root, parent_id), audit_provider(root, provider_id)
    require(read(folder / "parent-audit.json") == parent and read(folder / "provider-audit.json") == provider
            and provider["parentRunId"] == parent_id and [c["scenario"] for c in provider["scenarios"]] == ["drawing", "workspace"],
            "Actual parent/model audits differ")
    require(start["providerAllPassed"] is provider["allPassed"] and start["actualConsumersAtStart"] == 0
            and start["desktopInputStarted"] is False and start["AFComplete"] is False, "Actual preflight observation differs")
    require((start["runs"], start["cycles"], start["targetMs"], start["timeoutSeconds"]) == (2, 20, 6482, 1800 if route == "direct" else 900),
            "Original performance budgets differ")
    for key in ("runner", "preflight", "acceptanceBaseline"):
        require(sha(start[key]["path"]) == start[key]["sha256"], "Performance source/baseline changed")
    baseline = read(start["acceptanceBaseline"]["path"])
    require(baseline["expectedImage"]["sha256"] == IMAGE_HASH and baseline["expectedImage"]["size"] == [788, 411],
            "Original whole-image acceptance differs")
    returned_file = folder / "sdk-temporary-return.json"
    lease = read(returned_file)
    grant_file = root / ".local/sdk-coordination/analytic-owner-direct-g-grant.json"
    require(sha(returned_file) == start["sdkReturnSha256"] and lease["rootRunId"] == run_id
            and lease["state"] == "EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE"
            and lease["grantId"] == read(grant_file)["id"] and lease["originalGrantSha256"] == sha(grant_file)
            and "Performance" in lease["rootStages"] and lease["sdkWillStartBuildNativeDesktop"] is False
            and lease["requireExplicitReturnBeforeSdkResume"] is True, "Actual Performance lease differs")
    prep = read(root / ".local/evidence" / parent_id / "preparation.json")
    cache = Path(prep["inputs"]).parent.parent
    compiler = read(cache / "persistent/toolchains/dotnet10-401/qualification.json")
    require(start["compiler"]["version"] == compiler["version"] == "10.0.401"
            and Path(start["compiler"]["path"]) == Path(compiler["dotnet"])
            and sha(compiler["dotnet"]) == start["compiler"]["sha256"] == compiler["dotnetSha256"], "Actual fixed401 compiler/runtime differs")
    candidate = Path(start["candidate"])
    require(candidate == Path(parent["configurations"][0]["appDirectory"]), "Actual audited Release application required")
    expected_native = prep["sdk"]["native"]
    require({r["name"]: r["sha256"] for r in start["native"]} == expected_native and len(start["native"]) == 62,
            "Start inventory differs from exact parent native closure")
    payload = start["payload"]
    names = [r["path"] for r in payload]
    require(len({name.casefold() for name in names}) == len(names), "Duplicate application payload entry")
    require({str(p.relative_to(candidate)) for p in candidate.rglob("*") if p.is_file()} == set(names), "Complete app payload differs")
    for row in payload:
        path = candidate / row["path"]
        require(path.is_relative_to(candidate) and sha(path) == row["sha256"], "App payload changed")
    model_file = Path(start["input"]["path"])
    require(model_file == cache / "inputs/performance-original/MiniPC3.step"
            and sha(model_file) == start["input"]["sha256"] == MODEL_HASH and model_file.stat().st_size == 88258425,
            "Original persistent model changed")
    summary_file = folder / ("performance-direct-1" if route == "direct" else "performance-open-1") / "summary.json"
    summary = read(summary_file)
    require(summary["state"] == ("CORRECTNESS_PASS_PERFORMANCE_AS_RECORDED" if route == "direct" else
                                 "NEW_MAINTAINED_DRIVER_ORIGINAL_PRODUCTION_OPEN_CONDITIONS_PASS")
            and len(summary["runs"]) == 2, "Both actual runs must be terminal")
    cases, pids = [], []
    for number in (1, 2):
        run = summary_file.parent / ("run-" + str(number))
        process_start_file, process_end_file = run / "process-start.json", run / "process-exit.json"
        process_start, process_end = read(process_start_file), read(process_end_file)
        require(process_start["pid"] == process_end["pid"] and process_end["exitCode"] == 0
                and process_start["performanceStartSha256"] == sha(start_file), "Actual process/exit identity differs")
        expected_args = (["--m6-benchmark", str(model_file), str(run), "20"] if route == "direct" else
                         ["--m14-open-benchmark", str(model_file), str(run)])
        require(process_start["arguments"] == expected_args and process_start["coordinatorPid"] > 0,
                "Actual original application invocation differs")
        pids.append(process_start["pid"])
        result_file = run / "result.txt"
        require(result_file.read_text(encoding="utf-8-sig").startswith("PASS:"), "Actual production application failed")
        binding_file = run / "loaded-native.json"
        binding = read(binding_file)
        require(binding["pid"] == process_start["pid"], "Native observation belongs to another process")
        audit_payload(candidate, prep["sdk"]["managed"], expected_native, dict(observed=62, modules=binding["files"]))
        report_file = run / ("user-model-1-report.json" if route == "direct" else "report.json")
        metrics = validate_report(read(report_file), route)
        actual_summary = summary["runs"][number - 1]
        require(actual_summary["run"] == number and Path(actual_summary["report"]) == report_file,
                "Summary report identity differs")
        if route == "direct":
            require((run / "bindings.log").stat().st_size == 0, "Actual WPF binding errors")
            require(actual_summary["firstSubmitMs"] == metrics["firstCompleteSubmitMs"]
                    and actual_summary["firstVisibleSubmitMs"] == metrics["firstVisibleSubmitMs"]
                    and actual_summary["inputServiceP95Ms"] == metrics["inputServiceP95Ms"]
                    and actual_summary["targetMs"] == 6482 and actual_summary["targetMet"] is metrics["targetMet"],
                    "Measured target result differs from summary")
        else:
            png = run / "full-scene.png"
            data = png.read_bytes()
            require(data[:8] == b"\x89PNG\r\n\x1a\n" and struct.unpack(">II", data[16:24]) == (788, 411)
                    and sha(png) == actual_summary["screenshotSha256"].upper() == IMAGE_HASH,
                    "Actual complete original-size PNG digest differs")
            for key in ("stdout", "stderr"):
                require(sha(run / (key + ".log")) == process_end[key + "Sha256"], "Actual process logs changed")
            require(actual_summary["pid"] == process_start["pid"] and all(actual_summary[k] == metrics[k]
                    for k in ("firstVisibleFromClickMs", "fullSceneFromClickMs")), "Production open timing summary differs")
            metrics["completePng"] = reference(png)
        cases.append(dict(run=number, pid=process_start["pid"], **metrics, report=reference(report_file),
                          native=reference(binding_file), result=reference(result_file),
                          start=reference(process_start_file), terminal=reference(process_end_file)))
    require(len(set(pids)) == 2, "Two independent actual application process IDs required")
    return dict(schema=1, state="PHYSICAL_G_CURRENT_PERFORMANCE_ACTUAL_RESULTS_VERIFIED", runId=run_id, route=route,
                start=reference(start_file), summary=reference(summary_file), runs=cases, correctnessPassed=True,
                directTarget6482Ms=(all(r["targetMet"] for r in cases) if route == "direct" else None),
                providerAllPassed=provider["allPassed"], originalVerifierBytesRecovered=False,
                originalExpectedPngBytesRecovered=False, desktopInputStarted=False,
                physicalDisplayLatency="NOT MEASURED", oldArtifactsAccessed=False, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--save", action="store_true")
    args = parser.parse_args()
    result = audit(ROOT, args.run_id)
    if args.save:
        with (ROOT / ".local/evidence" / args.run_id / "performance-verification.json").open("x", encoding="utf-8") as f:
            json.dump(result, f, indent=2); f.write("\n")
    print(json.dumps(result, indent=2))
