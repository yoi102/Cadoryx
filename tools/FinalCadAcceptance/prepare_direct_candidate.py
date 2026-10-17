"""Prepare the full current54 source candidate without touching the old artifacts alias.

This starts no compiler, testhost, native library or model provider. A fresh owned
run must first be registered through Manage-ArtifactRuns -DirectPhysical. Source,
exact recovery inputs and evidence are kept outside the disposable build folder.
"""
from __future__ import annotations

import argparse
import base64
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools/ArtifactRetention"))
from artifact_storage import require_artifact_storage, _ordinary_ancestors
from sdk_delivery_package_evidence import inspect_delivery_packages

BASELINE = "capability-evidence/diagnostics/af1080-drawing-terminal-result/preparation.json"
ADDITIONAL_PROJECTS = (
    "tools/LmStudioTransportTests/LmStudioTransportTests.csproj",
    "tools/AgentSelectionContextTests/AgentSelectionContextTests.csproj",
    "tools/CadAgentWorkflowProbeRawTransport/CadAgentWorkflowProbeRawTransport.csproj",
    "tools/ExchangeSemanticTests/ExchangeSemanticTests.csproj",
)
VERSION = "8.0.1-preview.91"


def require(value, message):
    if not value:
        raise ValueError(message)


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()


def reference(path):
    return dict(path=str(path), sha256=sha(path))


def save_new(path, value):
    with Path(path).open("x", encoding="utf-8") as stream:
        json.dump(value, stream, indent=2, ensure_ascii=False)
        stream.write("\n")


def safe_snapshot_name(name):
    path = PurePosixPath(name)
    require(path.parts and not path.is_absolute() and ".." not in path.parts and "\\" not in name and ":" not in name,
            "Unsafe frozen source path")
    require(path.parts[0].casefold() not in {"artifacts", ".local", ".git"} and
            not any(part.casefold() in {"bin", "obj", "__pycache__"} for part in path.parts),
            "Frozen source cannot traverse output/cache or legacy artifacts")
    return path


def source_paths(root):
    raw = subprocess.check_output(["git", "ls-files", "--cached", "--others", "--exclude-standard", "-z"], cwd=root)
    names = sorted(set(os.fsdecode(item) for item in raw.split(b"\0") if item))
    result = []
    for name in names:
        path = PurePosixPath(name)
        require(not path.is_absolute() and ".." not in path.parts and "\\" not in name, "Unsafe source inventory path")
        # Filter names before any stat/read, including paths still in Git's index.
        if path.parts[0].casefold() in {"artifacts", ".local", ".git", "docs", "capability-evidence"}:
            continue
        if any(part.casefold() in {"bin", "obj", "__pycache__"} for part in path.parts):
            continue
        if name.endswith(".md") and not name.startswith("licenses/"):
            continue
        result.append(name)
    return result


def projects_and_original_provider(root):
    baseline = root / BASELINE
    rows = read(baseline)["payload"]
    projects = [row["path"] for row in rows if row["path"].endswith(".csproj")]
    require(len(projects) == len(set(projects)) == 50, "Retained original50 project inventory required")
    projects += list(ADDITIONAL_PROJECTS)
    require(len(projects) == len(set(projects)) == 54, "Complete current54 project inventory required")
    for name in projects:
        _ordinary_ancestors(root / name)
        require((root / name).is_file(), "Missing current candidate project: " + name)
    core = [node.attrib["Path"] for node in ET.parse(root / "Cadoryx.slnx").iter("Project")]
    require(set(core) <= set(projects), "Full application solution is not covered by current54")
    for name in ("Program.cs", "DrawingProviderProbe.cs", "WorkspaceProviderProbe.cs"):
        path = "tools/CadAgentWorkflowProbe/" + name
        matches = [row for row in rows if row["path"] == path]
        require(len(matches) == 1 and sha(root / path) == matches[0]["sha256"], "Original model prompts/assertions changed")
    return projects, baseline


def inspect_current91(root):
    require(ET.parse(root / "Directory.Build.props").findtext(".//OcctSharpVersion") == VERSION,
            "This recovery entry accepts only the current qualified91; receive another SDK independently first")
    baseline = read(root / "Cadoryx.wpf/runtime-baseline.json")
    require((baseline["occtSharpPackage"], baseline["nativeAbi"], baseline["bridgeVersion"]) ==
            (VERSION, "1.123", "0.138.0"), "Current runtime baseline changed")
    lock = read(root / "Cadoryx.Kernel.Occt/packages.lock.json")
    feed = root / ".local/nuget/occtsharp"
    _ordinary_ancestors(feed)
    packages = []
    for identity, item in lock["dependencies"]["net10.0"].items():
        if not identity.startswith("OcctSharp"):
            continue
        require(item["resolved"] == VERSION, "Mixed SDK package versions")
        file = feed / f"{identity.lower()}.{VERSION}.nupkg"
        _ordinary_ancestors(file)
        require(base64.b64encode(hashlib.sha512(file.read_bytes()).digest()).decode() == item["contentHash"],
                "SDK package differs from the committed lock: " + identity)
        packages.append(dict(name=file.name, sha256=sha(file)))
    # Independent, already retained complete manifests from exact91 reception.
    received_path = root / ".local/sdk-coordination/delivery-inspector-local91.json"
    received = read(received_path)
    require(received["state"] == "RETAINED_LOCAL91_EXACT14_MANAGED13_NATIVE62_INSPECTED_WITH_MANIFEST_HELPER",
            "Retained exact91 reception is missing")
    manifests = []
    for row in received["manifestSources"]:
        path = Path(row["path"])
        require(path.is_relative_to(root / ".local/evidence"), "Unexpected retained manifest location")
        _ordinary_ancestors(path)
        require(sha(path) == row["sha256"], "Retained exact91 manifest changed")
        manifests.append({Path(item["path"]).name: item["sha256"] for item in read(path)["files"]})
    native = next(values for values in manifests if "OcctSharp.Native.dll" in values)
    managed = next(values for values in manifests if "OcctSharp.dll" in values)
    require(len(native) == 62 and len(managed) == 13 and native["OcctSharp.Native.dll"].lower() == baseline["nativeSha256"],
            "Original complete91 payload/baseline mismatch")
    inspected = inspect_delivery_packages(feed, packages, VERSION, expected_managed=managed, expected_native=native)
    return dict(feed=str(feed), **inspected, replayInputs=[reference(feed / row["name"]) for row in packages],
                reception=reference(received_path), manifests=received["manifestSources"])


def inspect_received_development(root, receipt_path, receipt_sha256):
    """Accept an explicitly received development SDK without claiming full delivery."""
    receipt_path = Path(os.path.abspath(receipt_path))
    require(receipt_path.is_relative_to(root / ".local/evidence"),
            "Development reception must be retained in this checkout's evidence")
    _ordinary_ancestors(receipt_path)
    require(re.fullmatch(r"[0-9A-F]{64}", receipt_sha256 or "") and
            sha(receipt_path) == receipt_sha256, "Development reception SHA256 mismatch")
    received = read(receipt_path)
    require(received.get("schema") == 1 and
            received.get("state") == "RECEIVED_LOCAL_DEVELOPMENT14_MANAGED13_NATIVE62" and
            received.get("relevantHeadlessGatesPassed") is True and
            received.get("applicationAcceptance") == "NOT RUN" and
            received.get("publicPublication") == "NOT RUN",
            "An independently received development package family is required")
    version = received["version"]
    require(ET.parse(root / "Directory.Build.props").findtext(".//OcctSharpVersion") == version,
            "Application dependency differs from the received development SDK")
    baseline = read(root / "Cadoryx.wpf/runtime-baseline.json")
    require((baseline["occtSharpPackage"], baseline["nativeAbi"], baseline["bridgeVersion"]) ==
            (version, received["nativeAbi"], received["bridgeVersion"]),
            "Application runtime baseline differs from the received development SDK")
    manifests = {}
    for kind in ("managed", "native"):
        row = received[kind + "Manifest"]
        path = Path(row["path"])
        require(path.is_absolute() and ".." not in path.parts and
                path.is_relative_to(root / ".local/evidence"), "Manifest must be retained locally")
        _ordinary_ancestors(path)
        require(sha(path) == row["sha256"], "Received payload manifest changed")
        rows = read(path)["files"]
        values = {Path(item["path"]).name: item["sha256"] for item in rows}
        require(len(rows) == len(values) == (13 if kind == "managed" else 62),
                "Complete distinct managed13/native62 manifests are required")
        manifests[kind] = values
    require(manifests["native"]["OcctSharp.Native.dll"].lower() == baseline["nativeSha256"],
            "Application bridge hash differs from received payload")
    feed = Path(received["feed"])
    storage = require_artifact_storage(root, direct_physical=True)
    require(feed.is_absolute() and ".." not in feed.parts and feed.is_relative_to(storage.cache / "persistent"),
            "Development feed must be retained in the owned G persistent root")
    _ordinary_ancestors(feed)
    inspected = inspect_delivery_packages(feed, received["packages"], version,
        expected_managed=manifests["managed"], expected_native=manifests["native"])
    lock = read(root / "Cadoryx.Kernel.Occt/packages.lock.json")
    locked = {identity: item for identity, item in lock["dependencies"]["net10.0"].items()
              if identity.startswith("OcctSharp")}
    require(set(locked) == {row["id"] for row in inspected["packages"]},
            "Lock must cover the complete received SDK family")
    for row in inspected["packages"]:
        file = feed / row["name"]
        require(locked[row["id"]]["resolved"] == version and
                base64.b64encode(hashlib.sha512(file.read_bytes()).digest()).decode() ==
                locked[row["id"]]["contentHash"], "Development package differs from lock")
    return dict(feed=str(feed), **inspected,
        replayInputs=[reference(feed / row["name"]) for row in inspected["packages"]],
        reception=reference(receipt_path), developmentCandidate=True,
        fullSDKDelivery=received.get("fullSDKDelivery", "NOT RUN"),
        outstandingGates=received["outstandingGates"])


def prepare(root, run_id, *, sdk_reception=None, sdk_reception_sha256=None):
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", run_id) is not None and
            re.fullmatch(r"(?:con|prn|aux|nul|com[0-9]|lpt[0-9])", run_id, re.I) is None, "Invalid run ID")
    storage = require_artifact_storage(root, direct_physical=True)
    registry = root / f".local/artifact-retention/runs/{run_id}.json"
    _ordinary_ancestors(registry)
    run = read(registry)
    build = storage.cache / "runs" / run_id / "build"
    evidence = root / ".local/evidence" / run_id
    require(run["schema"] == 1 and run["id"] == run_id and run["state"] == "Active" and
            Path(run["root"]) == root and Path(run["build"]) == build and Path(run["evidence"]) == evidence,
            "Register a fresh owned active DirectPhysical run first")
    storage.reference(build, artifacts_only=True)
    marker = read(build / ".cadoryx-build-cache.json")
    require(marker["id"] == run_id and marker["kind"] == "rebuildable-output-only", "Build ownership marker differs")
    inputs = storage.cache / "inputs" / run_id
    storage.reference(inputs, artifacts_only=True)
    require(not inputs.exists() and not (evidence / "preparation.json").exists(), "Preserve previous candidate inputs/evidence")
    projects, baseline = projects_and_original_provider(root)
    require((sdk_reception is None) == (sdk_reception_sha256 is None),
            "Provide both development reception path and SHA256")
    sdk = (inspect_received_development(root, sdk_reception, sdk_reception_sha256)
           if sdk_reception is not None else inspect_current91(root))
    names = source_paths(root)
    for name in projects + ["Directory.Build.props", "Cadoryx.slnx", "global.json", "NuGet.Config"]:
        require(name in names, "Candidate source inventory omitted a required input: " + name)
    # Validate every input before creating the new source tree. No old alias is traversed.
    for name in names:
        _ordinary_ancestors(root / name)
        require((root / name).is_file(), "Source input disappeared: " + name)
    source = inputs / "source"
    source.mkdir(parents=True)
    rows = []
    for name in names:
        original = root / name
        destination = source / name
        destination.parent.mkdir(parents=True, exist_ok=True)
        content = original.read_bytes()
        with destination.open("xb") as stream:
            stream.write(content)
        value = hashlib.sha256(content).hexdigest().upper()
        require(sha(original) == value == sha(destination), "Source changed during candidate freeze: " + name)
        rows.append(dict(path=name, sha256=value))
    # Add a new config; do not rewrite the snapshotted root NuGet.Config or any lock.
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources"); ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="received-sdk", value=sdk["feed"])
    ET.SubElement(sources, "add", key="nuget.org", value="https://api.nuget.org/v3/index.json")
    mapping = ET.SubElement(config, "packageSourceMapping")
    ET.SubElement(ET.SubElement(mapping, "packageSource", key="received-sdk"), "package", pattern="OcctSharp*")
    ET.SubElement(ET.SubElement(mapping, "packageSource", key="nuget.org"), "package", pattern="*")
    config_path = inputs / "DirectNuGet.Config"
    ET.ElementTree(config).write(config_path, encoding="utf-8", xml_declaration=True)
    solution = ET.Element("Solution")
    for name in projects:
        ET.SubElement(solution, "Project", Path=name)
    solution_path = source / "DirectAllProjects.slnx"
    ET.ElementTree(solution).write(solution_path, encoding="utf-8", xml_declaration=True)
    raw = inputs / "raw-provider"
    subprocess.run([sys.executable, "-B", str(root / "tools/CadAgentWorkflowProbeRawTransport/generate.py"),
                    str(raw), "--direct-physical", "--baseline", str(baseline)], check=True, cwd=root)
    record = dict(schema=1, state="DIRECT_CURRENT54_SOURCE_PREPARED_NOT_BUILT_OR_ACCEPTED", runId=run_id,
        source=str(source), inputs=str(inputs), build=str(build), evidence=str(evidence),
        baseHead=subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip(),
        rootSource=rows, projectInventoryBaseline=reference(baseline), projects=projects,
        original50Retained=True, additional4=list(ADDITIONAL_PROJECTS), sdk=sdk,
        generatedInputs=[reference(config_path), reference(solution_path), reference(raw / "Program.cs"),
                         reference(raw / "projection-verification.json")],
        nugetConfig=str(config_path), rawProgramSource=str(raw / "Program.cs"),
        originalPromptsAndAssertionsAndBudgetsChanged=False, productionSourcesOverlaid=False,
        compilationStarted=False, oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / "preparation.json", record)
    return record


def verify(root, run_id):
    storage = require_artifact_storage(root, direct_physical=True)
    evidence = root / ".local/evidence" / run_id
    record = read(evidence / "preparation.json")
    require(record["schema"] == 1 and record["runId"] == run_id and
            Path(record["source"]) == storage.cache / "inputs" / run_id / "source", "Candidate identity changed")
    for row in record["rootSource"]:
        safe_snapshot_name(row["path"])
        file = Path(record["source"]) / row["path"]
        storage.reference(file, artifacts_only=True)
        require(sha(file) == row["sha256"], "Frozen candidate source changed: " + row["path"])
    for row in record["generatedInputs"] + record["sdk"]["replayInputs"]:
        storage.reference(Path(row["path"]))
        require(sha(row["path"]) == row["sha256"], "Generated/recovery input changed")
    require(len(record["projects"]) == 54, "Current54 project scope changed")
    return dict(state="DIRECT_CURRENT54_SOURCE_INPUTS_VERIFIED_NOT_BUILT", runId=run_id,
                sourceFiles=len(record["rootSource"]), projects=54, packages=14, AFComplete=False)


def replay(root, run_id, from_run_id):
    """Restore a fresh source candidate from retained inputs, never old bin/obj."""
    require(from_run_id != run_id and re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", from_run_id) is not None and
            re.fullmatch(r"(?:con|prn|aux|nul|com[0-9]|lpt[0-9])", run_id, re.I) is None,
            "A distinct exact frozen source run required")
    storage = require_artifact_storage(root, direct_physical=True)
    old_path = root / ".local/evidence" / from_run_id / "preparation.json"
    old = read(old_path)
    verify(root, from_run_id)
    inputs, build = storage.cache / "inputs" / run_id, storage.cache / "runs" / run_id / "build"
    evidence = root / ".local/evidence" / run_id
    run = read(root / ".local/artifact-retention/runs" / (run_id + ".json"))
    require(run["schema"] == 1 and run["id"] == run_id and run["state"] == "Active" and Path(run["root"]) == root
            and Path(run["build"]) == build and Path(run["evidence"]) == evidence,
            "Register a fresh owned active replay run first")
    storage.reference(inputs, artifacts_only=True)
    storage.reference(build, artifacts_only=True)
    marker = read(build / ".cadoryx-build-cache.json")
    require(marker["id"] == run_id and marker["kind"] == "rebuildable-output-only", "Replay build ownership differs")
    require(not inputs.exists() and not (evidence / "preparation.json").exists(), "Preserve prior replay attempts")
    source, raw = inputs / "source", inputs / "raw-provider"
    previous_source, previous_raw = Path(old["source"]), Path(old["rawProgramSource"]).parent
    generated = {
        Path(old["nugetConfig"]): inputs / "DirectNuGet.Config",
        previous_source / "DirectAllProjects.slnx": source / "DirectAllProjects.slnx",
        Path(old["rawProgramSource"]): raw / "Program.cs",
        previous_raw / "projection-verification.json": raw / "projection-verification.json",
    }
    require(len(old["generatedInputs"]) == 4 and set(generated) == {Path(r["path"]) for r in old["generatedInputs"]},
            "Unexpected original generated input inventory")
    names = [row["path"] for row in old["rootSource"]]
    require(len({name.casefold() for name in names}) == len(names), "Duplicate frozen source paths")
    copies = [(previous_source / row["path"], source / row["path"], row["sha256"]) for row in old["rootSource"]]
    copies += [(Path(row["path"]), generated[Path(row["path"])], row["sha256"]) for row in old["generatedInputs"]]
    # Every source was checked above. New destinations are solely owned G inputs;
    # failed partial copies remain, and a fresh ID is required for another try.
    for original, target, expected in copies:
        storage.reference(target, artifacts_only=True)
        data = original.read_bytes()
        require(hashlib.sha256(data).hexdigest().upper() == expected, "Retained replay input changed during copy")
        target.parent.mkdir(parents=True, exist_ok=True)
        with target.open("xb") as stream:
            stream.write(data)
    record = dict(old, state="DIRECT_CURRENT54_EXACT_FROZEN_REPLAY_PREPARED_NOT_BUILT_OR_ACCEPTED", runId=run_id,
                  source=str(source), inputs=str(inputs), build=str(build), evidence=str(evidence),
                  nugetConfig=str(inputs / "DirectNuGet.Config"), rawProgramSource=str(raw / "Program.cs"),
                  generatedInputs=[reference(p) for p in generated.values()], replayOf=reference(old_path),
                  originalProjectionReceiptRetained=reference(previous_raw / "projection-verification.json"),
                  compilationStarted=False, oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / "preparation.json", record)
    verify(root, run_id)
    return record


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "verify", "replay"))
    parser.add_argument("--run-id", required=True)
    parser.add_argument("--from-run-id", help="Retained frozen inputs for a fresh replay; never the mutable checkout")
    parser.add_argument("--sdk-reception", type=Path, help="Exact retained development SDK reception")
    parser.add_argument("--sdk-reception-sha256", help="Authenticated reception SHA256")
    args = parser.parse_args()
    # Validate ID in both modes before constructing a path.
    require(re.fullmatch(r"[a-z0-9][a-z0-9-]{0,79}", args.run_id) is not None, "Invalid run ID")
    require((args.mode == "replay") == (args.from_run_id is not None), "Only replay requires --from-run-id")
    require(args.mode == "prepare" or (args.sdk_reception is None and args.sdk_reception_sha256 is None),
            "Development SDK selection applies only to fresh preparation")
    result = (replay(ROOT, args.run_id, args.from_run_id) if args.mode == "replay" else
              prepare(ROOT, args.run_id, sdk_reception=args.sdk_reception,
                      sdk_reception_sha256=args.sdk_reception_sha256) if args.mode == "prepare" else verify(ROOT, args.run_id))
    print(json.dumps({key: result[key] for key in ("state", "runId")}))
