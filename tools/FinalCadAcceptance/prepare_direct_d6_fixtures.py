"""Recover the original D6 writer source and matrix without accessing old files.

This does not restore original archive bytes, compile, generate models or start
windows. The exact retained writer must later run against a qualified current app.
"""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path, PureWindowsPath
import sys

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha, verify as verify_parent
from prepare_direct_hosts import ordinary_files, registry, valid_id
sys.path.insert(0, str(ROOT / "tools/ArtifactRetention"))
from artifact_storage import require_artifact_storage, _ordinary_ancestors

ORIGINAL_PINS = {
    "FixtureWriter.cs": "3EE2615099505230274EB2F73D1DB89D2C7CE0DC3C608E626D7BE4872151EF7C",
    "FixtureWriter.csproj": "E8AB6E9EB11C99B379B6D1286DCA4FA14B5977AA7191637C27468CACE3CBE2C3",
}
MATRIX_SHA256 = "F84BC54AE2F9C8F4BE5B8C8AC236E6D42F43B0EA445CBA004D7E41A991FDA1CA"
HISTORY = "capability-evidence/AF_PENDING_D6_WINDOW_FIXTURES_VERIFICATION.json"
MATRIX = "capability-evidence/diagnostics/af1080-window-observer/verification.json"


def check_original_sources(proof, sources):
    # Legacy paths are labels in retained evidence; never stat or resolve them.
    rows = proof["source"]
    require(len(rows) == 2 and {PureWindowsPath(row["path"]).name: row["sha256"] for row in rows} == ORIGINAL_PINS,
            "Historical writer pins differ")
    require(set(sources) == set(ORIGINAL_PINS) and all(hashlib.sha256(sources[name]).hexdigest().upper() == expected
            for name, expected in ORIGINAL_PINS.items()), "Original fixture writer bytes differ")


def check_matrix(matrix):
    tuples = [(row["phase"], row["language"], row["label"], row["route"], row["fixture"]["sha256"]) for row in matrix]
    digest = hashlib.sha256(json.dumps(tuples, separators=(",", ":"), ensure_ascii=True).encode()).hexdigest().upper()
    require(len(tuples) == 36 and len(set(tuples)) == 36 and digest == MATRIX_SHA256,
            "Original ordered36 language/phase/label/route/fixture matrix changed")
    expected = {(kind + "-" + side) for kind in ("plane", "sphere", "cylinder") for side in ("positive", "negative")}
    require({row[2] for row in tuples} == expected and Counter(row[3] for row in tuples) == Counter(confirm=12, cancel=12, close=12),
            "Original six fixtures/routes differ")


def prepare(root, run_id, parent_id):
    valid_id(run_id); valid_id(parent_id)
    require(run_id != parent_id, "Fixture replay requires a distinct run")
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id)
    verify_parent(root, parent_id)
    parent_path = root / ".local/evidence" / parent_id / "preparation.json"
    parent = read(parent_path)
    historical, matrix_path = root / HISTORY, root / MATRIX
    proof, matrix = read(historical), read(matrix_path)["matrix"]
    originals = {name: root / "capability-evidence/diagnostics/d6-finite-newbody" / name for name in ORIGINAL_PINS}
    check_original_sources(proof, {name: path.read_bytes() for name, path in originals.items()})
    check_matrix(matrix)
    inputs = storage.cache / "inputs" / run_id
    storage.reference(inputs, artifacts_only=True)
    require(not inputs.exists() and not (evidence / "fixture-source-preparation.json").exists(), "Preserve previous fixture preparation")
    source = inputs / "source"
    copies = []
    original_files = {**originals, **{name: Path(parent["source"]) / name for name in ("Directory.Build.props", "global.json")}}
    for name, original in original_files.items():
        _ordinary_ancestors(original)
        expected = sha(original); content = original.read_bytes()
        destination = source / name
        destination.parent.mkdir(parents=True, exist_ok=True)
        with destination.open("xb") as stream:
            stream.write(content)
        require(sha(original) == sha(destination) == expected, "Fixture source changed during freeze")
        copies.append(dict(name=name, original=reference(original), copy=reference(destination)))
    retained = []
    for original, name in ((historical, "original-fixture-proof.json"), (matrix_path, "original-window-matrix.json")):
        target = inputs / name
        with target.open("xb") as stream:
            stream.write(original.read_bytes())
        require(sha(target) == sha(original), "Original fixture/matrix evidence changed")
        retained.append(reference(target))
    configurations = []
    for config in ("Release", "Debug"):
        discovery_path = root / ".local/evidence" / parent_id / "Discover" / (config + ".json")
        discovery = read(discovery_path); app = Path(discovery["appDirectory"])
        storage.reference(app, artifacts_only=True)
        require(app.is_relative_to(Path(parent["build"]) / "bin"), "Fixture candidate escapes parent build")
        configurations.append(dict(configuration=config, app=str(app), discovery=reference(discovery_path),
            payload=[dict(name=path.relative_to(app).as_posix(), sha256=sha(path)) for path in ordinary_files(app)]))
    record = dict(schema=1, state="ORIGINAL_D6_WRITER_BYTES_AND_ORDERED36_RECOVERED_NOT_COMPILED_OR_GENERATED",
        runId=run_id, parentRunId=parent_id, parentPreparation=reference(parent_path), source=str(source), build=str(build),
        evidence=str(evidence), sourceCopies=copies, historicalProof=reference(historical), originalMatrix=reference(matrix_path),
        retainedEvidence=retained, configurations=configurations, nugetConfig=parent["nugetConfig"],
        tool=reference(Path(__file__)), sourceBytesRecovered=True, originalArchiveBytesRecovered=False,
        plannedFixtureCount=6, originalWindowCases=36, readinessSeconds=30, windowDeadlineSeconds=300,
        sourceUnchanged=True, compiled=False, modelsGenerated=False, windowStarted=False,
        requires="Both parent full regressions and fresh FixtureBuild/FixtureRun SDK return before respective heavy stage",
        originalFixturePathsNeverAccessed=True, AFComplete=False)
    save_new(evidence / "fixture-source-preparation.json", record)
    verify(root, run_id)
    return record


def verify(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, e = registry(root, storage, run_id, require_active=False)
    record = read(e / "fixture-source-preparation.json")
    parent_id = valid_id(record["parentRunId"]); verify_parent(root, parent_id)
    parent_path = root / ".local/evidence" / parent_id / "preparation.json"; parent = read(parent_path)
    source = storage.cache / "inputs" / run_id / "source"
    require(record["schema"] == 1 and record["runId"] == run_id and run_id != parent_id
            and Path(record["evidence"]) == e and Path(record["source"]) == source and Path(record["build"]) == build
            and record["parentPreparation"] == reference(parent_path) and record["nugetConfig"] == parent["nugetConfig"], "Fixture source identity differs")
    require(record["tool"] == reference(Path(__file__)), "Fixture preparation tool changed; preserve attempt and use a fresh run")
    expected = set(ORIGINAL_PINS) | {"Directory.Build.props", "global.json"}
    require({row["name"] for row in record["sourceCopies"]} == expected and len(record["sourceCopies"]) == 4, "Exact four fixture inputs required")
    for row in record["sourceCopies"]:
        original = (root / "capability-evidence/diagnostics/d6-finite-newbody" / row["name"]) if row["name"] in ORIGINAL_PINS else Path(parent["source"]) / row["name"]
        target = source / row["name"]
        require(row["original"]["path"] == str(original) and row["copy"]["path"] == str(target), "Fixture source escaped pinned roots")
        _ordinary_ancestors(original); _ordinary_ancestors(target)
        require(reference(original) == row["original"] and reference(target) == row["copy"] and original.read_bytes() == target.read_bytes(), "Original fixture source bytes changed")
    require({path.relative_to(source).as_posix() for path in ordinary_files(source)} <= expected | {"packages.lock.json"}, "Unexpected fixture source or output file")
    historical, matrix = root / HISTORY, root / MATRIX
    require(record["historicalProof"] == reference(historical) and record["originalMatrix"] == reference(matrix), "Original evidence drifted")
    check_original_sources(read(historical), {name: (source / name).read_bytes() for name in ORIGINAL_PINS})
    check_matrix(read(matrix)["matrix"])
    expected_evidence = {"original-fixture-proof.json": historical, "original-window-matrix.json": matrix}
    require(len(record["retainedEvidence"]) == 2 and {Path(row["path"]).name for row in record["retainedEvidence"]} == set(expected_evidence), "Complete retained original evidence required")
    for row in record["retainedEvidence"]:
        path = Path(row["path"])
        require(path.parent == source.parent and sha(path) == row["sha256"] == sha(expected_evidence[path.name]), "Retained fixture/matrix evidence drifted")
    require(len(record["configurations"]) == 2 and {row["configuration"] for row in record["configurations"]} == {"Release", "Debug"}, "Both real app configurations required")
    for config in record["configurations"]:
        path = root / ".local/evidence" / parent_id / "Discover" / (config["configuration"] + ".json")
        require(config["discovery"] == reference(path) and config["app"] == read(path)["appDirectory"], "Parent fixture app changed")
        app = Path(config["app"]); actual = ordinary_files(app)
        require({p.relative_to(app).as_posix() for p in actual} == {row["name"] for row in config["payload"]}
                and len(actual) == len(config["payload"]), "Complete fixture parent payload changed")
        for row in config["payload"]:
            require(sha(app / row["name"]) == row["sha256"], "Fixture parent app bytes changed")
    return record


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "verify")); parser.add_argument("--run-id", required=True)
    parser.add_argument("--parent-run-id"); args = parser.parse_args()
    require((args.mode == "prepare") == (args.parent_run_id is not None), "Only prepare takes a parent ID")
    result = prepare(ROOT, args.run_id, args.parent_run_id) if args.mode == "prepare" else verify(ROOT, args.run_id)
    print(json.dumps(dict(state=result["state"], runId=args.run_id, sourceBytesRecovered=True,
                         originalArchiveBytesRecovered=False, modelsGeneratedByThisCommand=False, AFComplete=False)))
