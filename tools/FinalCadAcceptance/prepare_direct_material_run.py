"""Freeze material82 runtime dependencies; start no compiler, native code or input."""
from pathlib import Path
import argparse

from prepare_direct_candidate import ROOT, read, reference, require, save_new
from prepare_direct_hosts import registry, valid_id
from prepare_direct_material import verify as verify_host_source
from artifact_storage import require_artifact_storage

TOOLS = ('prepare_direct_material_run.py', 'run-direct-material.ps1', 'audit_direct_material.py',
         'build-direct-material-hosts.ps1', 'audit_direct_material_hosts.py')


def prepare(root, run_id, host_run_id, provider_run_id):
    for value in (run_id, host_run_id, provider_run_id): valid_id(value)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id)
    host = verify_host_source(root, host_run_id)
    require(len({run_id, host_run_id, provider_run_id, host['parentRunId']}) == 4, 'Distinct runtime and dependencies required')
    record = dict(schema=1, state='DIRECT_ORIGINAL_MATERIAL82_RUNTIME_PREPARED_NOT_EXECUTED', runId=run_id,
        hostRunId=host_run_id, providerRunId=provider_run_id, parentRunId=host['parentRunId'],
        build=str(build), evidence=str(evidence), hostPreparation=reference(root / '.local/evidence' / host_run_id / 'material-source-preparation.json'),
        configurations=['Release','Debug'], originalCases=82, originalFrames=346, frameSize=[480,320],
        tools=[reference(Path(__file__).with_name(n)) for n in TOOLS], originalPngBytesRecovered=False,
        nativeStarted=False, desktopInputStarted=False, oldArtifactsAccessed=False, AFComplete=False)
    save_new(evidence / 'material-run-preparation.json', record)
    verify(root, run_id)
    return record


def verify(root, run_id):
    valid_id(run_id)
    storage = require_artifact_storage(root, direct_physical=True)
    build, evidence = registry(root, storage, run_id, require_active=False)
    record = read(evidence / 'material-run-preparation.json')
    for key in ('hostRunId','providerRunId','parentRunId'): valid_id(record[key])
    host = verify_host_source(root, record['hostRunId'])
    require(record['schema'] == 1 and record['runId'] == run_id and Path(record['build']) == build
            and Path(record['evidence']) == evidence and record['parentRunId'] == host['parentRunId']
            and len({run_id, record['hostRunId'], record['providerRunId'], record['parentRunId']}) == 4,
            'Material runtime ownership or dependencies differ')
    require(record['configurations'] == ['Release','Debug'] and record['originalCases'] == 82
            and record['originalFrames'] == 346 and record['frameSize'] == [480,320]
            and record['originalPngBytesRecovered'] is False and record['nativeStarted'] is False
            and record['desktopInputStarted'] is False and record['oldArtifactsAccessed'] is False
            and record['AFComplete'] is False, 'Original material conditions differ')
    require(record['hostPreparation'] == reference(root / '.local/evidence' / record['hostRunId'] / 'material-source-preparation.json'), 'Material host preparation changed')
    require(record['tools'] == [reference(Path(__file__).with_name(n)) for n in TOOLS], 'Material runtime tools changed; preserve and use a new run')
    return record


def runtime_context(root, run_id, configuration):
    require(configuration in ('Release','Debug'), 'Exact original configuration required')
    record = verify(root, run_id)
    from audit_direct_candidate import audit as audit_parent
    from audit_direct_provider import audit as audit_provider
    from audit_direct_material_hosts import audit as audit_hosts
    audit_parent(root, record['parentRunId'])
    provider = audit_provider(root, record['providerRunId'])
    require(provider['parentRunId'] == record['parentRunId']
            and [r['scenario'] for r in provider['scenarios']] == ['drawing','workspace'], 'Both actual original provider terminal outcomes required')
    hosts = audit_hosts(root, record['hostRunId'])
    proof = root / '.local/evidence' / record['hostRunId'] / 'material-host-build-verification.json'
    require(read(proof) == hosts, 'Independently audited material host required')
    rows = [r for r in hosts['hosts'] if r['label'] == 'renderer82' and r['configuration'] == configuration]
    require(len(rows) == 1, 'Exact actual renderer configuration required')
    source = verify_host_source(root, record['hostRunId'])
    parent = read(root / '.local/evidence' / record['parentRunId'] / 'preparation.json')
    return dict(runId=run_id, parentRunId=record['parentRunId'], configuration=configuration,
        candidate=rows[0]['output'], hostProof=reference(proof),
        baseline=reference(Path(source['source']) / 'original/original82-baseline.json'),
        expectedManifest=rows[0]['expectedManifest'], sdk=parent['sdk'],
        compiler=read(root / '.local/evidence' / record['parentRunId'] / 'Build/summary.json')['compiler'],
        providerOutcomes=[dict(scenario=r['scenario'], passed=r['passed'], completedTurns=r['completedTurns']) for r in provider['scenarios']],
        originalCases=82, originalFrames=346, frameSize=[480,320], physicalDisplayAcceptance=False, AFComplete=False)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=('prepare','verify','context'))
    parser.add_argument('--run-id', required=True); parser.add_argument('--host-run-id'); parser.add_argument('--provider-run-id')
    parser.add_argument('--configuration', choices=('Release','Debug'))
    args = parser.parse_args()
    require((args.mode == 'prepare') == (args.host_run_id is not None)
            and (args.mode == 'prepare') == (args.provider_run_id is not None), 'Only prepare accepts both host/provider dependencies')
    require((args.mode == 'context') == (args.configuration is not None), 'Only actual runtime context selects a configuration')
    result = (prepare(ROOT, args.run_id, args.host_run_id, args.provider_run_id) if args.mode == 'prepare' else
              runtime_context(ROOT, args.run_id, args.configuration) if args.mode == 'context' else verify(ROOT, args.run_id))
    print(__import__('json').dumps(result))
