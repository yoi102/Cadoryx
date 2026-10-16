"""Freeze the original recovery/main/D6 observers for owned physical-G builds.

Preparation never compiles or starts windows. Building still requires both actual
parent regressions and a fresh SDK HostBuild return. Runtime gates are separate.
"""
from __future__ import annotations

import argparse
from pathlib import Path
import re
import sys

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha, verify as verify_parent
sys.path.insert(0, str(ROOT / "tools/ArtifactRetention"))
from artifact_storage import _ordinary_ancestors, require_artifact_storage

PROJECTS = {
    "recovery24": "tools/CadRecoveryWindowProbe/ViewportRecovery/WpfAutoRecoveryConsumer.csproj",
    "main-status36": "tools/CurrentCadCandidate/MainStatusRecoveryRevision/MainStatusRecoveryRevision.csproj",
    "d6-window36": "tools/CadFiniteSurfaceWindowProbe/WindowHost.csproj",
}
CONFIG_FILES = ("Directory.Build.props", "global.json", "NuGet.Config",
                "tools/CadRecoveryWindowProbe/Directory.Build.props", "tools/CadRecoveryWindowProbe/Directory.Build.targets")
D6_SOURCE = "tools/CadFiniteSurfaceWindowProbe/WindowHost.cs"
NEEDLE = b"            var editor=host.Editor;"
DELTA = b"            host.ShowInTaskbar=true; // Harness-only Computer Use modal discovery.\n"


def valid_id(value):
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", value) is not None
            and re.fullmatch(r"(?:con|prn|aux|nul|com[0-9]|lpt[0-9])", value, re.I) is None, "Invalid run ID")
    return value


def ordinary_files(folder):
    """Reject a reparse point before visiting any of its children or contents."""
    pending = [folder]
    files = []
    while pending:
        current = pending.pop()
        _ordinary_ancestors(current)
        for path in current.iterdir():
            _ordinary_ancestors(path)
            if path.is_file():
                files.append(path)
            elif path.is_dir():
                pending.append(path)
    return sorted(files)


def verify_frozen_payload(folder, payload):
    files = ordinary_files(folder)
    require(len(files) == len(payload) and {p.relative_to(folder).as_posix() for p in files} == {row["name"] for row in payload},
            "Complete build-time payload inventory differs")
    for row in payload:
        require(sha(folder / row["name"]) == row["sha256"], "Build-time payload bytes changed")


def expected_source(name, original):
    if name != D6_SOURCE:
        return original
    require(original.count(NEEDLE) == 1, "Original D6 modal anchor missing or ambiguous")
    return original.replace(NEEDLE, DELTA + NEEDLE, 1)


def selected_sources(prep):
    prefixes = tuple(str(Path(name).parent).replace("\\", "/") + "/" for name in PROJECTS.values())
    rows = [row for row in prep["rootSource"] if row["path"] in CONFIG_FILES
            or row["path"].startswith(prefixes)]
    names = [row["path"] for row in rows]
    require(len(names) == len(set(names)) and all(name in names for name in (*PROJECTS.values(), *CONFIG_FILES, D6_SOURCE)),
            "Original observer sources/configuration are incomplete")
    return rows


def validate_source_inventory(names, expected):
    generated_locks = {str(Path(name).parent / "packages.lock.json").replace("\\", "/") for name in PROJECTS.values()}
    require(expected <= names and names <= expected | generated_locks, "Unexpected source/build output appeared inside frozen host inputs")


def registry(root, storage, run_id, *, require_active=True):
    row = read(root / ".local/artifact-retention/runs" / (run_id + ".json"))
    build, evidence = storage.cache / "runs" / run_id / "build", root / ".local/evidence" / run_id
    require(row["id"] == run_id and row["schema"] == 1 and Path(row["root"]) == root
            and Path(row["build"]) == build and Path(row["evidence"]) == evidence, "Fresh owned active host run required")
    require(row["state"] == "Active" or not require_active and row["state"] == "Completed",
            "Fresh active run required for preparation/build; only active or completed runs can be verified")
    if row["state"] == "Completed":
        qualification = row.get("qualification", {})
        receipt = Path(qualification.get("path", ""))
        require(receipt.is_absolute() and receipt.is_relative_to(evidence)
                and ".." not in receipt.relative_to(evidence).parts and row.get("outcome") in ("Passed", "Failed"),
                "Completed host qualification escaped owned evidence")
        _ordinary_ancestors(receipt)
        require(receipt.is_file() and sha(receipt) == qualification.get("sha256"), "Completed host qualification bytes changed")
        completed = read(receipt)
        require(completed.get("runId") == run_id and completed.get("outcome") == row["outcome"],
                "Completed host qualification identity differs")
    marker = read(build / ".cadoryx-build-cache.json")
    require(marker["id"] == run_id and marker["kind"] == "rebuildable-output-only", "Host build ownership marker differs")
    return build, evidence


def prepare(root, run_id, parent_id):
    valid_id(run_id); valid_id(parent_id)
    require(run_id != parent_id, "Host output requires a distinct run ID")
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id)
    verify_parent(root, parent_id)
    parent_path = root / ".local/evidence" / parent_id / "preparation.json"
    parent = read(parent_path)
    inputs = storage.cache / "inputs" / run_id
    source = inputs / "source"
    storage.reference(inputs, artifacts_only=True)
    require(not inputs.exists() and not (evidence / "host-preparation.json").exists(), "Preserve every previous host preparation")
    # A source-only preparation may precede the full runtime. No incomplete
    # parent is usable by the Build driver, which audits both terminal TRX files.
    configurations = []
    for config in ("Release", "Debug"):
        discovery_path = root / ".local/evidence" / parent_id / "Discover" / (config + ".json")
        discovery = read(discovery_path)
        app = Path(discovery["appDirectory"])
        storage.reference(app, artifacts_only=True)
        require(app.is_relative_to(Path(parent["build"]) / "bin"), "Parent app escaped its owned build")
        payload = []
        for path in ordinary_files(app):
            payload.append(dict(name=path.relative_to(app).as_posix(), sha256=sha(path)))
        require(payload and (app / "Cadoryx.wpf.exe").is_file(), "Actual frozen application payload required")
        configurations.append(dict(configuration=config, app=str(app), discovery=reference(discovery_path), payload=payload))
    rows = selected_sources(parent)
    copies = []
    for row in rows:
        original = Path(parent["source"]) / row["path"]
        _ordinary_ancestors(original)
        require(sha(original) == row["sha256"], "Frozen parent observer changed")
        content = expected_source(row["path"], original.read_bytes())
        destination = source / row["path"]
        storage.reference(destination, artifacts_only=True)
        destination.parent.mkdir(parents=True, exist_ok=True)
        with destination.open("xb") as stream:
            stream.write(content)
        require(sha(original) == row["sha256"], "Parent source changed during host freeze")
        copies.append(dict(name=row["path"], original=reference(original), copy=reference(destination),
                           soleDelta="host.ShowInTaskbar=true" if row["path"] == D6_SOURCE else None))
    record = dict(schema=1, state="DIRECT_ORIGINAL_SIX_HOSTS_SOURCE_PREPARED_NOT_BUILT_OR_RUN", runId=run_id,
        parentRunId=parent_id, parentPreparation=reference(parent_path), source=str(source), build=str(build),
        evidence=str(evidence), projects=PROJECTS, sourceCopies=copies, configurations=configurations,
        toolSources=[reference(Path(__file__)), reference(Path(__file__).with_name("build-direct-hosts.ps1")),
                     reference(Path(__file__).with_name("audit_direct_hosts.py"))],
        nugetConfig=parent["nugetConfig"], originalReadinessSeconds=30, recoveryDeadlineSeconds=900,
        D6DeadlineSeconds=300, recoveryCases=24, recoverySaves=48, recoveryImages=52, mainCases=36, mainImages=144,
        D6Cases=36, D6FixturesNotRestored=True, from36HostNotIncluded=True, hostInjectsInput=False,
        assertionsAndBudgetsChanged=False, productionChanged=False, compilationStarted=False,
        windowStarted=False, oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / "host-preparation.json", record)
    verify(root, run_id)
    return record


def verify(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id, require_active=False)
    record = read(evidence / "host-preparation.json")
    parent_id = valid_id(record["parentRunId"])
    verify_parent(root, parent_id)
    parent_path = root / ".local/evidence" / parent_id / "preparation.json"
    require(record["runId"] == run_id and record["schema"] == 1 and record["projects"] == PROJECTS
            and record["parentPreparation"] == reference(parent_path)
            and Path(record["source"]) == storage.cache / "inputs" / run_id / "source"
            and Path(record["build"]) == build and Path(record["evidence"]) == evidence,
            "Host preparation identity differs")
    parent = read(parent_path)
    require(record["nugetConfig"] == parent["nugetConfig"], "Exact qualified91 restore mapping required")
    expected_tools = {str(Path(__file__).with_name(name)) for name in ("prepare_direct_hosts.py", "build-direct-hosts.ps1", "audit_direct_hosts.py")}
    require(len(record["toolSources"]) == 3 and {row["path"] for row in record["toolSources"]} == expected_tools,
            "Frozen host tooling set differs")
    for row in record["toolSources"]:
        require(sha(Path(row["path"])) == row["sha256"], "Host tooling changed after preparation; preserve attempt and use a fresh run")
    expected_rows = selected_sources(parent)
    require({row["name"] for row in record["sourceCopies"]} == {row["path"] for row in expected_rows}
            and len(record["sourceCopies"]) == len(expected_rows), "Complete frozen observer source set differs")
    for row in record["sourceCopies"]:
        original, copy = Path(row["original"]["path"]), Path(row["copy"]["path"])
        require(original == Path(parent["source"]) / row["name"] and copy == Path(record["source"]) / row["name"], "Observer path escaped source roots")
        _ordinary_ancestors(original); _ordinary_ancestors(copy)
        require(sha(original) == row["original"]["sha256"] and sha(copy) == row["copy"]["sha256"]
                and copy.read_bytes() == expected_source(row["name"], original.read_bytes()), "Observer drift or extra source changes")
    source = Path(record["source"])
    names = set()
    for path in ordinary_files(source):
        names.add(path.relative_to(source).as_posix())
    expected = {row["name"] for row in record["sourceCopies"]}
    validate_source_inventory(names, expected)
    require({row["configuration"] for row in record["configurations"]} == {"Release", "Debug"}
            and len(record["configurations"]) == 2, "Both real parent configurations required")
    for config in record["configurations"]:
        discovery_path = root / ".local/evidence" / parent_id / "Discover" / (config["configuration"] + ".json")
        require(config["discovery"] == reference(discovery_path), "Parent discovery drifted")
        app = Path(config["app"])
        require(app == Path(read(discovery_path)["appDirectory"]), "Host parent payload differs")
        _ordinary_ancestors(app)
        paths = ordinary_files(app)
        require({p.relative_to(app).as_posix() for p in paths} == {row["name"] for row in config["payload"]}
                and len(paths) == len(config["payload"]), "Complete parent payload set changed")
        for row in config["payload"]:
            path = app / row["name"]; _ordinary_ancestors(path)
            require(sha(path) == row["sha256"], "Parent payload bytes changed")
    return record


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "verify"))
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--parent-run-id")
    args = parser.parse_args()
    require((args.mode == "prepare") == (args.parent_run_id is not None), "Only prepare takes a parent ID")
    result = prepare(ROOT, args.run_id, args.parent_run_id) if args.mode == "prepare" else verify(ROOT, args.run_id)
    print(__import__("json").dumps(dict(state=result["state"], runId=args.run_id, sourceCopies=len(result["sourceCopies"]),
                                       compilationStarted=False, windowStarted=False, AFComplete=False)))
