"""Prepare unchanged recovery24/main36 assertions for physical-G runtime.

Preparation freezes auditor inputs only. Actual runtime requires qualified parent
regressions, the exact host builds and a new Recovery-only resource return.
"""
from __future__ import annotations

import argparse
import ast
from pathlib import Path

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import ordinary_files, registry, valid_id, verify as verify_hosts
from artifact_storage import require_artifact_storage

LABELS = ("recovery24", "main-status36")
AUDITORS = {"recovery24": "audit-recovery24.py", "main-status36": "audit-main-status36.py"}
TOOLS = ("prepare_direct_recovery.py", "direct_recovery_context.py", "run-direct-recovery.ps1",
         "audit_direct_recovery.py", "prepare_direct_hosts.py", "audit_direct_hosts.py")
MAIN_MATRIX = dict(planned=36, cultures=["en-US", "zh-CN", "ja-JP"],
                   nativeLosses=["native-presentation-loss", "native-owner-disposed"],
                   routes=["recover", "detach-before-dispatch", "cleanup-callback-fails"], failedActivePane=[0, 1])


def assertion_trees(text):
    return [ast.dump(n) for n in ast.walk(ast.parse(text)) if isinstance(n, ast.Assert)]


def project(original, adapter):
    needle = "Path(__file__).with_name('recovery-current.py')"
    require(original.count(needle) == 1, "Original recovery adapter anchor missing or duplicated")
    result = original.replace(needle, "Path(" + repr(str(adapter)) + ")")
    outputs = ("output = draft / (runtime + '-verification.json')", "out = draft / (runtime + '-verification.json')")
    require(sum(result.count(n) for n in outputs) == 1, "Original audit receipt output anchor differs")
    for needle in outputs:
        result = result.replace(needle, needle.split(" = ")[0] + " = Path(current.AUDIT_OUTPUT)")
    result = result.replace("PASS_LOCAL87CU1_CURRENT_F5_D7", "PASS_DIRECT_CURRENT")
    result = result.replace("fullBoth7117=", "fullBothNondeferred=")
    result = result.replace("currentF5D7/local87cu1", "direct/current")
    require(assertion_trees(result) == assertion_trees(original), "Original recovery assertions changed")
    return result


def prepare(root, run_id, host_run_id):
    valid_id(run_id); valid_id(host_run_id)
    require(run_id != host_run_id, "Runtime needs a distinct run")
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id)
    host = verify_hosts(root, host_run_id)
    source = storage.cache / "inputs" / run_id / "auditors"
    storage.reference(source, artifacts_only=True)
    require(not source.exists() and not (evidence / "recovery-preparation.json").exists(), "Preserve original runtime preparations")
    source.mkdir(parents=True)
    copies = []
    for label in LABELS:
        original = root / "tools/CurrentCadCandidate" / AUDITORS[label]
        content = project(original.read_text(encoding="utf-8-sig"), Path(__file__).with_name("direct_recovery_context.py"))
        copied = source / AUDITORS[label]
        with copied.open("x", encoding="utf-8") as stream:
            stream.write(content)
        copies.append(dict(label=label, original=reference(original), projected=reference(copied),
                           assertions=len(assertion_trees(content)), assertionsUnchanged=True))
    record = dict(schema=1, state="DIRECT_RECOVERY_ORIGINAL_ASSERTIONS_PREPARED_NOT_RUNTIME", runId=run_id,
        hostRunId=host_run_id, parentRunId=host["parentRunId"], source=str(source), build=str(build), evidence=str(evidence),
        hostPreparation=reference(root / ".local/evidence" / host_run_id / "host-preparation.json"), projections=copies,
        tools=[reference(Path(__file__).with_name(n)) for n in TOOLS], matrix=MAIN_MATRIX,
        recovery24=24, recoverySaves=48, recoveryImages=52, main36=36, mainImages=144,
        readinessSecondsEach=30, observationDeadlineSeconds=900,
        runtimeStarted=False, desktopInputStarted=False, oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / "recovery-preparation.json", record)
    verify(root, run_id)
    return record


def verify(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id, require_active=False)
    prep = read(evidence / "recovery-preparation.json")
    host_id = valid_id(prep["hostRunId"]); host = verify_hosts(root, host_id)
    source = storage.cache / "inputs" / run_id / "auditors"
    require(prep["schema"] == 1 and prep["runId"] == run_id and prep["parentRunId"] == host["parentRunId"]
            and Path(prep["source"]) == source and Path(prep["build"]) == build and Path(prep["evidence"]) == evidence
            and prep["hostPreparation"] == reference(root / ".local/evidence" / host_id / "host-preparation.json")
            and prep["matrix"] == MAIN_MATRIX and prep["runtimeStarted"] is False
            and prep["readinessSecondsEach"] == 30 and prep["observationDeadlineSeconds"] == 900,
            "Recovery source preparation identity differs")
    require(len(prep["tools"]) == len(TOOLS) and {Path(r["path"]) for r in prep["tools"]} ==
            {Path(__file__).with_name(n) for n in TOOLS}, "Recovery tool inventory differs")
    for row in prep["tools"]:
        require(reference(Path(row["path"])) == row, "Recovery tooling changed; use a fresh runtime run")
    require(len(prep["projections"]) == 2 and {r["label"] for r in prep["projections"]} == set(LABELS), "Both original auditor projections required")
    for row in prep["projections"]:
        original = root / "tools/CurrentCadCandidate" / AUDITORS[row["label"]]
        copied = source / AUDITORS[row["label"]]
        require(row["original"] == reference(original) and row["projected"] == reference(copied)
                and copied.read_text(encoding="utf-8") == project(original.read_text(encoding="utf-8-sig"), Path(__file__).with_name("direct_recovery_context.py"))
                and row["assertionsUnchanged"] is True, "Original recovery assertion projection changed")
    require({p.name for p in ordinary_files(source)} == set(AUDITORS.values()), "Unknown auditor source/output in frozen inputs")
    return prep


def accepted_application(root, run_id, label, ui_culture_revision=False):
    require(label in LABELS and not ui_culture_revision, "Only original recovery24/main36 conditions are admitted")
    prep = verify(root, run_id)
    from audit_direct_hosts import audit as audit_hosts
    from audit_direct_candidate import audit as audit_parent
    hosts = audit_hosts(root, prep["hostRunId"]); parent = audit_parent(root, prep["parentRunId"])
    host_path = root / ".local/evidence" / prep["hostRunId"] / "hosts-verification.json"
    full_path = root / ".local/evidence" / prep["parentRunId"] / "full-verification.json"
    require(read(host_path) == hosts and read(full_path) == parent, "Saved host/full audits differ from actual current evidence")
    selected = [r for r in hosts["hosts"] if r["label"] == label and r["configuration"] == "Release"]
    require(len(selected) == 1, "Exact qualified original Release host required")
    host = selected[0]
    candidate = next(r for r in parent["configurations"] if r["configuration"] == "Release")["appDirectory"]
    parent_preparation = root / ".local/evidence" / prep["parentRunId"] / "preparation.json"
    sdk = read(parent_preparation)["sdk"]
    app = dict(candidate=candidate, native=[dict(name=n, sha256=h) for n, h in sdk["native"].items()], build=reference(parent_preparation))
    fixture = dict(candidate=host["output"], payload=[dict(path=r["name"], sha256=r["sha256"]) for r in host["payload"]],
                   compiledAgainst=reference(parent_preparation), matrix=MAIN_MATRIX)
    return app, reference(full_path), fixture, host_path, root / ".local/evidence" / run_id / "recovery-preparation.json"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "verify", "runtime-context")); parser.add_argument("--run-id", required=True)
    parser.add_argument("--host-run-id"); parser.add_argument("--label", choices=LABELS)
    args = parser.parse_args()
    if args.mode == "prepare":
        require(args.host_run_id is not None and args.label is None, "prepare needs only an exact host run")
        result = prepare(ROOT, args.run_id, args.host_run_id)
    elif args.mode == "verify":
        require(args.host_run_id is None and args.label is None, "verify takes no new identities")
        result = verify(ROOT, args.run_id)
    else:
        require(args.host_run_id is None and args.label is not None, "runtime-context needs an original label")
        prep = verify(ROOT, args.run_id)
        app, full, fixture, host_path, prep_path = accepted_application(ROOT, args.run_id, args.label)
        parent = read(ROOT / ".local/evidence" / prep["parentRunId"] / "preparation.json")
        compiler = read(ROOT / ".local/evidence" / prep["parentRunId"] / "Build/summary.json")["compiler"]
        candidate = fixture["candidate"] if args.label == "recovery24" else app["candidate"]
        result = dict(runId=args.run_id, label=args.label, parentRunId=prep["parentRunId"], hostRunId=prep["hostRunId"],
            candidate=candidate, hook=str(Path(fixture["candidate"]) / "MainStatusRecovery.dll") if args.label == "main-status36" else None,
            sdk=parent["sdk"], compiler=compiler, full=full, hostProof=reference(host_path), preparation=reference(prep_path))
    print(__import__("json").dumps(result))
