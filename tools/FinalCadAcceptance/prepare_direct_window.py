"""Freeze original D6/From36 window intents without launching native work."""
from __future__ import annotations

import argparse
from pathlib import Path

from prepare_direct_candidate import ROOT, read, reference, require, save_new
from prepare_direct_hosts import registry, valid_id, verify as verify_hosts
from prepare_direct_from_host import check_matrix as check_from_matrix, verify as verify_from
from prepare_direct_d6_fixtures import MATRIX, check_matrix as check_d6_matrix, verify as verify_fixtures
from artifact_storage import require_artifact_storage

TOOLS = ("prepare_direct_window.py", "run-direct-window.ps1", "audit_direct_window.py")


def evidence_required(kind, phase):
    require(kind in ("d6", "from") and phase in ("create", "edit"), "Unknown original window kind/phase")
    if kind == "d6":
        return {"INVENTORY_CLEARED_EXPLICIT_SELECTION", "MISSING_LIMIT_PREVIEW_REJECTED", "NEAR_PREVIEW_READY",
                "BRANCH_INVALIDATED_READY_PREVIEW", "FAR_PREVIEW_REJECTED", "NEAR_PREVIEW_RESTORED"}
    return {"INVENTORY_UNTIL_CLEARED", "MISSING_UNTIL_PREVIEW_REJECTED", "NEAR_PREVIEW_READY", "FROM_FAR_INVALIDATED",
            "NEAR_PREVIEW_RESTORED", "PROFILE_PLANE_INVALIDATED", "FROM_MODE_RETURNED_INVALIDATED", "NEAR_PREVIEW_FINAL_READY",
            "INITIAL_FROM_RETAINED" if phase == "edit" else "MISSING_FROM_PREVIEW_REJECTED",
            "FROM_FAR_EDIT_FROZEN_EXPLAINED" if phase == "edit" else "FROM_FAR_CREATE_PREVIEW_REJECTED"}


def source_context(root, kind, host_run_id, fixture_run_id):
    valid_id(host_run_id)
    if kind == "d6":
        require(fixture_run_id is not None, "Original D6 needs its exact new fixture source run")
        valid_id(fixture_run_id)
        host = verify_hosts(root, host_run_id); fixture = verify_fixtures(root, fixture_run_id)
        require(host["parentRunId"] == fixture["parentRunId"], "D6 host/fixtures have different parents")
        matrix = read(root / MATRIX)["matrix"]; check_d6_matrix(matrix)
        intents = [dict(index=i, phase=r["phase"], language=r["language"], route=r["route"], label=r["label"],
                        originalFixtureSha256=r["fixture"]["sha256"]) for i, r in enumerate(matrix)]
        return host["parentRunId"], intents, [reference(root / ".local/evidence" / host_run_id / "host-preparation.json"),
            reference(root / ".local/evidence" / fixture_run_id / "fixture-source-preparation.json"), reference(root / MATRIX)]
    require(kind == "from" and fixture_run_id is None, "From36 uses its two actual product fixtures, not D6 fixture6")
    host = verify_from(root, host_run_id)
    original = read(Path(host["source"]) / "source-preparation.json"); check_from_matrix(original)
    intents = [dict(index=i, phase=r["phase"], language=r["language"], route=r["route"], surface=r["surface"],
                    label=Path(r["fixture"]["path"]).stem, fixture=r["fixture"]) for i, r in enumerate(original["matrix"])]
    return host["parentRunId"], intents, [reference(root / ".local/evidence" / host_run_id / "from-host-preparation.json"),
                                                reference(Path(host["source"]) / "source-preparation.json")]


def prepare(root, run_id, kind, host_run_id, fixture_run_id, provider_run_id, recovery_run_id):
    for value in (run_id, host_run_id, provider_run_id, recovery_run_id): valid_id(value)
    require(len({run_id, host_run_id, provider_run_id, recovery_run_id}) == 4, "Window, host, provider and recovery runs must be distinct")
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id)
    parent, matrix, sources = source_context(root, kind, host_run_id, fixture_run_id)
    require(parent not in {run_id, host_run_id, provider_run_id, recovery_run_id}, "Window dependencies need a distinct parent")
    if fixture_run_id is not None:
        require(fixture_run_id not in {run_id, host_run_id, provider_run_id, recovery_run_id, parent}, "Distinct D6 fixture run required")
    record = dict(schema=1, state="DIRECT_ORIGINAL_ORDERED_WINDOW36_SOURCE_PREPARED_NOT_RUNTIME", runId=run_id,
        kind=kind, hostRunId=host_run_id, fixtureRunId=fixture_run_id, parentRunId=parent,
        providerRunId=provider_run_id, recoveryRunId=recovery_run_id, build=str(build), evidence=str(evidence),
        matrix=matrix, sourceReferences=sources, tools=[reference(Path(__file__).with_name(n)) for n in TOOLS],
        readinessSeconds=30, observationDeadlineSeconds=300, originalOrderedCases=36,
        originalD6AndFromMatricesSeparate=True, observerInjectsInput=False, nativeStarted=False, windowStarted=False,
        oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / "window-preparation.json", record)
    verify(root, run_id)
    return record


def verify(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id, require_active=False)
    record = read(evidence / "window-preparation.json")
    for key in ("hostRunId", "providerRunId", "recoveryRunId"): valid_id(record[key])
    require(len({run_id, record["hostRunId"], record["providerRunId"], record["recoveryRunId"], record["parentRunId"]}) == 5,
            "Window dependency identities overlap")
    if record["fixtureRunId"] is not None:
        require(record["fixtureRunId"] not in {run_id, record["hostRunId"], record["providerRunId"], record["recoveryRunId"], record["parentRunId"]},
                "D6 fixture dependency overlaps another run")
    parent, matrix, sources = source_context(root, record["kind"], record["hostRunId"], record["fixtureRunId"])
    require(record["schema"] == 1 and record["runId"] == run_id and record["parentRunId"] == parent
            and Path(record["build"]) == build and Path(record["evidence"]) == evidence
            and record["matrix"] == matrix and record["sourceReferences"] == sources
            and len(matrix) == record["originalOrderedCases"] == 36 and record["readinessSeconds"] == 30
            and record["observationDeadlineSeconds"] == 300 and record["originalD6AndFromMatricesSeparate"] is True
            and record["observerInjectsInput"] is False and record["windowStarted"] is False,
            "Original window source matrix or conditions differ")
    require(len(record["tools"]) == len(TOOLS) and {Path(r["path"]) for r in record["tools"]} ==
            {Path(__file__).with_name(n) for n in TOOLS}, "Window tooling inventory differs")
    for row in record["tools"]:
        require(row == reference(Path(row["path"])), "Window tooling changed; preserve source preparation and use fresh run")
    return record


def runtime_context(root, run_id, index):
    require(type(index) is int and 0 <= index < 36, "Original window index must be 0..35")
    record = verify(root, run_id)
    from audit_direct_candidate import audit as audit_parent
    from audit_direct_provider import audit as audit_provider
    from audit_direct_recovery import audit_label as audit_recovery
    audit_parent(root, record["parentRunId"])
    provider = audit_provider(root, record["providerRunId"])
    require(provider["parentRunId"] == record["parentRunId"] and [r["scenario"] for r in provider["scenarios"]] == ["drawing", "workspace"],
            "Both original model outcomes must be terminal and belong to this parent")
    # Honest model FAIL is retained; it cannot become a window/model PASS.
    recovery_prep = read(root / ".local/evidence" / record["recoveryRunId"] / "recovery-preparation.json")
    require(recovery_prep["parentRunId"] == record["parentRunId"], "Original recovery has a different parent")
    recoveries = [audit_recovery(root, record["recoveryRunId"], label) for label in ("recovery24", "main-status36")]
    if record["kind"] == "d6":
        from audit_direct_hosts import audit as audit_hosts
        from audit_direct_d6_fixtures import audit_runtime as audit_fixtures
        hosts = audit_hosts(root, record["hostRunId"]); generated = audit_fixtures(root, record["fixtureRunId"])
        row = generated["matrix"][index]; intent = record["matrix"][index]
        require(all(row[k] == intent[k] for k in ("index", "phase", "language", "route", "label"))
                and row["originalFixture"]["sha256"] == intent["originalFixtureSha256"], "Generated model changed original ordered D6 intent")
        selected = [r for r in hosts["hosts"] if r["label"] == "d6-window36" and r["configuration"] == "Release"]
        fixture, host_proof = row["fixture"], root / ".local/evidence" / record["hostRunId"] / "hosts-verification.json"
    else:
        from audit_direct_from_host import audit as audit_hosts
        hosts = audit_hosts(root, record["hostRunId"]); intent = record["matrix"][index]
        selected = [r for r in hosts["hosts"] if r["label"] == "from-window36" and r["configuration"] == "Release"]
        fixture, host_proof = intent["fixture"], root / ".local/evidence" / record["hostRunId"] / "from-host-build-verification.json"
    require(len(selected) == 1 and read(host_proof) == hosts, "Exact independently audited Release window host required")
    require(reference(Path(fixture["path"])) == fixture, "Exact current window fixture changed")
    parent_prep = read(root / ".local/evidence" / record["parentRunId"] / "preparation.json")
    return dict(runId=run_id, parentRunId=record["parentRunId"], kind=record["kind"], index=index,
        intent=intent, fixture=fixture, candidate=selected[0]["output"], hostProof=reference(host_proof),
        compiler=read(root / ".local/evidence" / record["parentRunId"] / "Build/summary.json")["compiler"], sdk=parent_prep["sdk"],
        providerOutcomes=[dict(scenario=r["scenario"], passed=r["passed"], completedTurns=r["completedTurns"]) for r in provider["scenarios"]],
        recoveries=recoveries, readinessSeconds=30, observationDeadlineSeconds=300, AFComplete=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=("prepare", "verify", "runtime-context")); parser.add_argument("--run-id", required=True)
    parser.add_argument("--kind", choices=("d6", "from")); parser.add_argument("--host-run-id"); parser.add_argument("--fixture-run-id")
    parser.add_argument("--provider-run-id"); parser.add_argument("--recovery-run-id"); parser.add_argument("--index", type=int)
    args = parser.parse_args()
    if args.mode == "prepare":
        require(all(v is not None for v in (args.kind, args.host_run_id, args.provider_run_id, args.recovery_run_id)) and args.index is None,
                "Window source preparation needs explicit kind/host/provider/recovery IDs")
        result = prepare(ROOT, args.run_id, args.kind, args.host_run_id, args.fixture_run_id, args.provider_run_id, args.recovery_run_id)
    else:
        require(all(v is None for v in (args.kind,args.host_run_id,args.fixture_run_id,args.provider_run_id,args.recovery_run_id)), "Do not replace frozen window source identities")
        result = verify(ROOT, args.run_id) if args.mode == "verify" else runtime_context(ROOT, args.run_id, args.index)
    print(__import__("json").dumps(result))
