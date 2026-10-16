"""Bind the prepared original From36 observer to the current physical-G parent.

This prepares build inputs only. It never runs a compiler, native code or window.
"""
from __future__ import annotations

import argparse
from itertools import product
from pathlib import Path

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha, verify as verify_parent
from prepare_direct_hosts import ordinary_files, registry, valid_id, verify_frozen_payload
from artifact_storage import require_artifact_storage, _ordinary_ancestors

TOOLS = ("prepare_direct_from_host.py", "build-direct-from-host.ps1", "audit_direct_from_host.py")


def check_matrix(record):
    require(record["state"] == "ADDITIONAL_FROM_WINDOW36_SOURCE_PREPARED_NOT_COMPILED_NOT_RUN"
            and record["directPhysical"] is True and record["oldArtifactsAccessed"] is False
            and record["originalD6MatrixUnchanged"] is True and record["observerInjectsInput"] is False
            and record["nativeReplayUndoRedoPersistenceAssetsAndBindingChecksRetained"] is True
            and record["readinessSeconds"] == 30 and record["deadlineSeconds"] == 300
            and record["expectedVolumeMm3"] == 80 and record["toleranceMm3"] == 1e-5
            and record["compiled"] is False and record["windowRun"] is False and record["AFComplete"] is False,
            "Original From source preparation contract differs")
    fixtures = record["fixtures"]
    require(len(fixtures) == 2 and [f["surface"] for f in fixtures] == ["Bezier", "BSpline"]
            and [f["extendedControls"] for f in fixtures] == ["PASS", "NOT RUN"],
            "Original two From fixtures/extended controls differ")
    expected = [dict(surface=f["surface"], fixture=f["fixture"], language=lang, route=route, phase=phase)
                for f, lang, route, phase in product(fixtures, ("en-US", "zh-CN", "ja-JP"),
                                                    ("confirm", "cancel", "close"), ("create", "edit"))]
    require(record["matrix"] == expected, "Original ordered From36 matrix differs")


def source_inputs(root, storage, run_id):
    inputs = storage.cache / "inputs" / run_id
    storage.reference(inputs, artifacts_only=True)
    _ordinary_ancestors(inputs)
    original = inputs / "source-preparation.json"
    record = read(original); check_matrix(record)
    parent_id = valid_id(record["parentReleaseProof"]["parentRunId"])
    verify_parent(root, parent_id)
    parent_path = root / ".local/evidence" / parent_id / "preparation.json"
    parent = read(parent_path)
    require(record["parentReleaseProof"]["preparation"] == reference(parent_path), "From parent changed")
    require(record["parentReleaseProof"]["fullBothConfigurationAuditRequiredBeforeWindow"] is True,
            "Both parent configurations remain required")
    originals = {Path(parent["source"]) / "tools/CadFiniteSurfaceWindowProbe" / n
                 for n in ("WindowHost.cs", "WindowHost.csproj")}
    require(len(record["originalSources"]) == 2 and {Path(r["path"]) for r in record["originalSources"]} == originals,
            "Original observer source identity differs")
    generated = {inputs / n for n in ("WindowHost.cs", "WindowHost.csproj")}
    require(len(record["generatedSources"]) == 2 and {Path(r["path"]) for r in record["generatedSources"]} == generated,
            "From generated source identity differs")
    maintained = {Path(__file__).with_name(n) for n in ("prepare-from-window.py", "from-window-observer.cs.txt")}
    require(len(record["maintainedInputs"]) == 2 and {Path(r["path"]) for r in record["maintainedInputs"]} == maintained,
            "From maintained transform inputs differ")
    # Paths are matched to their owned roots before inspecting referenced files.
    for row in record["originalSources"] + record["generatedSources"] + record["maintainedInputs"]:
        p = Path(row["path"]); _ordinary_ancestors(p)
        require(reference(p) == row, "Frozen From source bytes changed")
    release_dir = root / ".local/evidence" / parent_id / "FullRegression"
    proof = record["parentReleaseProof"]
    for key, path in (("releaseTrx", release_dir / "Release/runtime.trx"),
                      ("native", release_dir / "full-Release-actual-native.json"),
                      ("terminal", release_dir / "full-Release-exit.json")):
        require(proof[key] == reference(path), "Actual From fixture parent evidence changed")
    base = release_dir / "full-Release-from-product"
    for fixture in record["fixtures"]:
        file, result = Path(fixture["fixture"]["path"]), Path(fixture["result"]["path"])
        require(file.name == "span.cadoryx" and result == file.parent / "result.json"
                and file.parent.parent == base, "From fixture escaped actual product output")
        for row in (fixture["fixture"], fixture["result"]):
            _ordinary_ancestors(Path(row["path"]))
            require(reference(Path(row["path"])) == row, "Actual product fixture/result changed")
    return inputs, original, record, parent_path, parent


def prepare(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id)
    source, original, record, parent_path, parent = source_inputs(root, storage, run_id)
    require(run_id != parent["runId"], "Distinct From host run required")
    require(not (evidence / "from-host-preparation.json").exists(), "Preserve previous From host preparation")
    copies = []
    for name in ("Directory.Build.props", "global.json"):
        file = Path(parent["source"]) / name; destination = source / name
        _ordinary_ancestors(file)
        with destination.open("xb") as stream:
            stream.write(file.read_bytes())
        copies.append(dict(original=reference(file), copy=reference(destination)))
    configurations = []
    for config in ("Release", "Debug"):
        discovery = root / ".local/evidence" / parent["runId"] / "Discover" / (config + ".json")
        app = Path(read(discovery)["appDirectory"])
        storage.reference(app, artifacts_only=True)
        require(app.is_relative_to(Path(parent["build"]) / "bin"), "Parent app escaped its build")
        configurations.append(dict(configuration=config, app=str(app), discovery=reference(discovery),
            payload=[dict(name=p.relative_to(app).as_posix(), sha256=sha(p)) for p in ordinary_files(app)]))
    result = dict(schema=1, state="FROM36_HOST_SOURCE_BOUND_NOT_BUILT_OR_RUN", runId=run_id,
        parentRunId=parent["runId"], parentPreparation=reference(parent_path), originalPreparation=reference(original),
        source=str(source), build=str(build), evidence=str(evidence), projects={"from-window36": "WindowHost.csproj"},
        sourceCopies=copies, configurations=configurations, nugetConfig=parent["nugetConfig"],
        toolSources=[reference(Path(__file__).with_name(n)) for n in TOOLS],
        originalOrdered36Retained=True, readinessSeconds=30, deadlineSeconds=300,
        compilationStarted=False, windowStarted=False, oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / "from-host-preparation.json", result)
    verify(root, run_id)
    return result


def verify(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id, require_active=False)
    source, original, record, parent_path, parent = source_inputs(root, storage, run_id)
    prep = read(evidence / "from-host-preparation.json")
    require(prep["schema"] == 1 and prep["runId"] == run_id and prep["parentRunId"] == parent["runId"]
            and prep["parentPreparation"] == reference(parent_path) and prep["originalPreparation"] == reference(original)
            and Path(prep["source"]) == source and Path(prep["build"]) == build and Path(prep["evidence"]) == evidence
            and prep["projects"] == {"from-window36": "WindowHost.csproj"}
            and prep["nugetConfig"] == parent["nugetConfig"], "From host preparation identity differs")
    require(len(prep["toolSources"]) == len(TOOLS) and {Path(r["path"]) for r in prep["toolSources"]} ==
            {Path(__file__).with_name(n) for n in TOOLS}, "From host tool set differs")
    for row in prep["toolSources"]:
        require(reference(Path(row["path"])) == row, "From host tools changed; preserve attempt and use fresh run")
    require(len(prep["sourceCopies"]) == 2 and {Path(r["copy"]["path"]).name for r in prep["sourceCopies"]} ==
            {"Directory.Build.props", "global.json"}, "From build configuration scope differs")
    for row in prep["sourceCopies"]:
        file, copied = Path(row["original"]["path"]), Path(row["copy"]["path"])
        require(file == Path(parent["source"]) / copied.name and copied == source / copied.name,
                "From build configuration escaped inputs")
        _ordinary_ancestors(file); _ordinary_ancestors(copied)
        require(reference(file) == row["original"] and reference(copied) == row["copy"]
                and sha(file) == sha(copied), "From build configuration bytes differ")
    names = {p.relative_to(source).as_posix() for p in ordinary_files(source)}
    required = {"WindowHost.cs", "WindowHost.csproj", "source-preparation.json", "Directory.Build.props", "global.json"}
    require(required <= names <= required | {"packages.lock.json"}, "Unknown source or in-place build output in From inputs")
    require(len(prep["configurations"]) == 2 and {r["configuration"] for r in prep["configurations"]} == {"Release", "Debug"},
            "Both From parent payloads required")
    for row in prep["configurations"]:
        discovery = root / ".local/evidence" / parent["runId"] / "Discover" / (row["configuration"] + ".json")
        require(row["discovery"] == reference(discovery) and row["app"] == read(discovery)["appDirectory"],
                "From actual application identity differs")
        storage.reference(Path(row["app"]), artifacts_only=True)
        verify_frozen_payload(Path(row["app"]), row["payload"])
    return prep


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "verify")); parser.add_argument("--run-id", required=True)
    args = parser.parse_args()
    result = prepare(ROOT, args.run_id) if args.mode == "prepare" else verify(ROOT, args.run_id)
    print(__import__("json").dumps(result))
