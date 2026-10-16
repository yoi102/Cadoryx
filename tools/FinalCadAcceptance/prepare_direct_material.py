"""Prepare original material82 and the read-only UI observer in physical G inputs.

No compiler, native library, model request or window starts here. Old artifacts
paths in historical records are data only and are never inspected.
"""
from __future__ import annotations

import argparse
from pathlib import Path

from prepare_direct_candidate import ROOT, VERSION, read, reference, require, save_new, sha, verify as verify_parent
from prepare_direct_hosts import ordinary_files, registry, valid_id, verify_frozen_payload
from artifact_storage import require_artifact_storage, _ordinary_ancestors
from audit_direct_candidate import audit_disk_payload

PROGRAM_SHA = "2B6456BB44CD799261DB6678565620F416BBDE3075039C9C9BD2CB294DECD9CE"
PROPS_SHA = "0D6AF3F824B71AE75FE0786768CF7FCB5205344B80C858CC2BD132940105194F"
CARRIER = "tools/CadMaterialRendererProbe"
OBSERVER = "tools/CadMaterialDesktopProbe"
PROJECTS = {"renderer82": "renderer82/MaterialAuthoringConsumer.csproj", "material-observer": "observer/MaterialDesktopObserver.csproj"}
SOURCE_NAMES = {"original/Original82.cs.txt", "Directory.Build.props", "original/original82-baseline.json",
                "global.json", "renderer82/Program.cs", *PROJECTS.values(), "observer/StartupHook.cs",
                "expected-Release.json", "expected-Debug.json"}


def project(original, version):
    import hashlib
    require(hashlib.sha256(original).hexdigest().upper() == PROGRAM_SHA, "Original82 source bytes differ from historical receipt")
    require(version == VERSION == "8.0.1-preview.91", "This original62 projection requires the exact current91 package closure")
    text = original.decode("utf-8")
    replacements = (("8.0.1-preview.31.cadoryx.curve-inspection.26", version),
                    ("Expected SDK26.", "Expected direct G current91."),
                    ("revision9 SDK26 viewport", "direct G current91 viewport"))
    for before, after in replacements:
        require(text.count(before) == 1 and after not in text, "Ambiguous original material runtime identity anchor")
        text = text.replace(before, after, 1)
    restored = text
    for before, after in reversed(replacements):
        restored = restored.replace(after, before, 1)
    require(restored.encode("utf-8") == original, "Material projection changed an original case or assertion")
    return text.encode("utf-8")


def copy_new(original, target):
    _ordinary_ancestors(original); _ordinary_ancestors(target)
    target.parent.mkdir(parents=True, exist_ok=True)
    with target.open("xb") as stream:
        stream.write(original.read_bytes())
    require(sha(original) == sha(target), "Material input copy differs")
    return dict(original=reference(original), copy=reference(target))


def prepare(root, run_id, parent_run_id):
    valid_id(run_id); valid_id(parent_run_id)
    require(run_id != parent_run_id, "Material hosts need a distinct owned run")
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id)
    verify_parent(root, parent_run_id)
    parent_path = root / ".local/evidence" / parent_run_id / "preparation.json"
    parent = read(parent_path)
    source = storage.cache / "inputs" / run_id / "source"
    storage.reference(source, artifacts_only=True); _ordinary_ancestors(source)
    require(not source.exists() and not (evidence / "material-source-preparation.json").exists(), "Preserve prior material source attempts")
    original = root / CARRIER / "Original82.cs.txt"
    props = root / CARRIER / "Original.Directory.Build.props.txt"
    baseline = root / CARRIER / "original82-baseline.json"
    require(sha(props) == PROPS_SHA, "Original standalone WPF props differ")
    expected = read(baseline)
    require(expected["originalProgramSha256"] == PROGRAM_SHA and expected["originalPropsSha256"] == PROPS_SHA
            and len(expected["expectedCaseNames"]) == len(set(expected["expectedCaseNames"])) == 82
            and len(expected["frames"]) == 346 and expected["originalPngBytesRecovered"] is False,
            "Original82/346 retained metadata differs")
    program = project(original.read_bytes(), VERSION)
    copies = [copy_new(original, source / "original/Original82.cs.txt"),
              copy_new(props, source / "Directory.Build.props"),
              copy_new(baseline, source / "original/original82-baseline.json"),
              copy_new(Path(parent["source"]) / "global.json", source / "global.json")]
    renderer = source / "renderer82"; renderer.mkdir()
    with (renderer / "Program.cs").open("xb") as stream: stream.write(program)
    project_path = renderer / "MaterialAuthoringConsumer.csproj"
    with project_path.open("x", encoding="utf-8") as stream:
        stream.write('''<Project Sdk="Microsoft.NET.Sdk">
 <PropertyGroup><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
 <ItemGroup>
  <Compile Include="Program.cs" />
  <Reference Include="$(CandidatePayload)/*.dll"><Private>true</Private></Reference>
  <Content Include="$(CandidatePayload)/occt/*.*"><Link>occt/%(Filename)%(Extension)</Link><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory></Content>
  <None Include="$(ExpectedManifest)" Link="expected.json" CopyToOutputDirectory="PreserveNewest" />
 </ItemGroup>
</Project>
''')
    for name in ("StartupHook.cs", "MaterialDesktopObserver.csproj"):
        copies.append(copy_new(Path(parent["source"]) / OBSERVER / name, source / "observer" / name))
    configurations = []
    for config in ("Release", "Debug"):
        discovery = root / ".local/evidence" / parent_run_id / "Discover" / (config + ".json")
        d = read(discovery); app, tests = Path(d["appDirectory"]), Path(d["testDirectory"])
        for path in (app, tests):
            storage.reference(path, artifacts_only=True)
            require(path.is_relative_to(Path(parent["build"]) / "bin"), "Material parent payload escaped its build")
        shared = sorted(p for p in app.glob("Cadoryx*.dll") if (tests / p.name).is_file())
        require(len(shared) == 17 and all(sha(p) == sha(tests / p.name) for p in shared), "Complete original17 shared production payload required")
        audit_disk_payload(app, parent["sdk"]["managed"], parent["sdk"]["native"])
        managed = [dict(name=p.name, sha256=sha(p)) for p in shared] + [dict(name=n, sha256=s) for n, s in parent["sdk"]["managed"].items()]
        require(len(managed) == len({r["name"] for r in managed}) == 30, "Original17 plus SDK13 identity closure differs")
        manifest = source / ("expected-" + config + ".json")
        save_new(manifest, dict(build=reference(parent_path), sourceCount=len(parent["rootSource"]), managed=managed,
            native=[dict(name=n, sha256=s) for n, s in parent["sdk"]["native"].items()]))
        configurations.append(dict(configuration=config, app=str(app), discovery=reference(discovery),
            expectedManifest=reference(manifest), payload=[dict(name=p.relative_to(app).as_posix(), sha256=sha(p)) for p in ordinary_files(app)]))
    result = dict(schema=1, state="DIRECT_ORIGINAL_MATERIAL82_AND_READONLY_UI_OBSERVER_SOURCE_PREPARED_NOT_BUILT",
        runId=run_id, parentRunId=parent_run_id, parentPreparation=reference(parent_path), source=str(source),
        build=str(build), evidence=str(evidence), copies=copies,
        projects=PROJECTS,
        configurations=configurations, frozenInputs=[reference(p) for p in ordinary_files(source)], tool=reference(Path(__file__)),
        original82=82, originalFrames=346, frameSize=[480,320], runtimeIdentityOnlyProjection=True,
        originalPngBytesRecovered=False, compileStarted=False, runtimeStarted=False, desktopInputStarted=False,
        requires="Actual both full parent regressions; fresh exact HostBuild scope before compilation, model terminal outcomes and new runtime scope before renderer/window work",
        oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / "material-source-preparation.json", result)
    verify(root, run_id)
    return result


def verify(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id, require_active=False)
    record = read(evidence / "material-source-preparation.json")
    valid_id(record["parentRunId"]); verify_parent(root, record["parentRunId"])
    source = storage.cache / "inputs" / run_id / "source"
    require(record["schema"] == 1 and record["runId"] == run_id and Path(record["source"]) == source
            and Path(record["build"]) == build and Path(record["evidence"]) == evidence
            and record["tool"] == reference(Path(__file__)) and record["original82"] == 82
            and record["originalFrames"] == 346 and record["frameSize"] == [480,320]
            and record["projects"] == PROJECTS and record["parentRunId"] != run_id
            and record["runtimeIdentityOnlyProjection"] is True and record["runtimeStarted"] is False
            and record["compileStarted"] is False and record["desktopInputStarted"] is False
            and record["originalPngBytesRecovered"] is False,
            "Material source identity or original conditions differ")
    parent_path = root / ".local/evidence" / record["parentRunId"] / "preparation.json"
    require(record["parentPreparation"] == reference(parent_path), "Material parent preparation changed")
    files = ordinary_files(source)
    # Empty-reference restore may add no lock at all, or a lock beside either project.
    allowed_locks = {source / "renderer82/packages.lock.json", source / "observer/packages.lock.json"}
    frozen = {Path(r["path"]): r for r in record["frozenInputs"]}
    require(len(frozen) == len(record["frozenInputs"]) == len(SOURCE_NAMES)
            and set(frozen) == {source / n for n in SOURCE_NAMES}
            and set(frozen) <= set(files) <= set(frozen) | allowed_locks, "Unknown or incomplete material source or in-place build output")
    for path, row in frozen.items():
        require(path.is_relative_to(source) and ".." not in path.relative_to(source).parts and reference(path) == row,
                "Frozen material source bytes changed")
    parent = read(parent_path)
    expected_copies = {(root / CARRIER / "Original82.cs.txt", source / "original/Original82.cs.txt"),
        (root / CARRIER / "Original.Directory.Build.props.txt", source / "Directory.Build.props"),
        (root / CARRIER / "original82-baseline.json", source / "original/original82-baseline.json"),
        (Path(parent["source"]) / "global.json", source / "global.json"),
        *((Path(parent["source"]) / OBSERVER / name, source / "observer" / name)
          for name in ("StartupHook.cs", "MaterialDesktopObserver.csproj"))}
    require(len(record["copies"]) == len(expected_copies)
            and {(Path(r["original"]["path"]), Path(r["copy"]["path"])) for r in record["copies"]} == expected_copies,
            "Material inputs escaped original carrier or frozen parent observer")
    for row in record["copies"]:
        require(reference(Path(row["original"]["path"])) == row["original"]
                and reference(Path(row["copy"]["path"])) == row["copy"]
                and row["original"]["sha256"] == row["copy"]["sha256"], "Material input provenance changed")
    require(sha(source / "original/Original82.cs.txt") == PROGRAM_SHA and sha(source / "Directory.Build.props") == PROPS_SHA
            and (source / "renderer82/Program.cs").read_bytes() == project((source / "original/Original82.cs.txt").read_bytes(), VERSION),
            "Original82 or reversible identity projection changed")
    require(len(record["configurations"]) == 2 and {r["configuration"] for r in record["configurations"]} == {"Release","Debug"}, "Both material parent configurations required")
    for row in record["configurations"]:
        discovery = root / ".local/evidence" / record["parentRunId"] / "Discover" / (row["configuration"] + ".json")
        require(row["discovery"] == reference(discovery) and row["app"] == read(discovery)["appDirectory"], "Material app identity changed")
        storage.reference(Path(row["app"]), artifacts_only=True)
        verify_frozen_payload(Path(row["app"]), row["payload"])
        manifest = source / ("expected-" + row["configuration"] + ".json")
        require(row["expectedManifest"] == reference(manifest), "Material expected runtime envelope changed")
    return record


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "verify")); parser.add_argument("--run-id", required=True)
    parser.add_argument("--parent-run-id"); args = parser.parse_args()
    require((args.mode == "prepare") == (args.parent_run_id is not None), "Only preparation accepts an explicit parent")
    result = prepare(ROOT, args.run_id, args.parent_run_id) if args.mode == "prepare" else verify(ROOT, args.run_id)
    print(__import__("json").dumps(result))
