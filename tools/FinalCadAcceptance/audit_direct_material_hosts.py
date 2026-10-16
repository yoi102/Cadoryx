"""Audit material observer/renderer builds without granting runtime acceptance."""
from __future__ import annotations

import argparse
from collections import Counter
from pathlib import Path
import re

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import ordinary_files, valid_id, verify_frozen_payload
from prepare_direct_material import PROJECTS, verify
from audit_direct_candidate import audit as audit_parent, audit_disk_payload


def verify_material_payload(label, output, candidate, expected_path, sdk):
    ordinary_files(output)
    if label == 'material-observer':
        require((output / 'MaterialDesktopObserver.dll').is_file(), 'Compiled material startup hook missing')
        return
    require(label == 'renderer82' and (output / 'MaterialAuthoringConsumer.exe').is_file(), 'Compiled original82 executable missing')
    expected = read(expected_path)
    require(len(expected['managed']) == 30 and len(expected['native']) == 62, 'Original30/62 identity envelope required')
    for row in expected['managed']:
        require(sha(output / row['name']) == row['sha256'] == sha(candidate / row['name']), 'Renderer managed payload differs from actual parent')
    audit_disk_payload(output, sdk['managed'], sdk['native'])
    require(sha(output / 'expected.json') == sha(expected_path), 'Renderer expected manifest differs from frozen parent')


def audit(root, run_id):
    valid_id(run_id)
    prep = verify(root, run_id)
    evidence = root / '.local/evidence' / run_id
    stage = evidence / 'HostBuild'
    require(not (stage / 'failure.json').exists(), 'Actual material host build failed')
    terminal = stage / 'summary.json'
    summary = read(terminal)
    require(summary['runId'] == run_id and summary['parentRunId'] == prep['parentRunId']
            and summary['preparationSha256'] == sha(evidence / 'material-source-preparation.json')
            and summary['rendererStarted'] is False and summary['windowStarted'] is False
            and summary['AFComplete'] is False, 'Material build terminal identity differs')
    require(read(stage / 'parent-audit.json') == audit_parent(root, prep['parentRunId']), 'Both actual complete parent regressions required')
    lease_path = stage / 'sdk-return.json'
    lease = read(lease_path)
    grant = root / '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
    require(sha(lease_path) == summary['sdkReturnSha256'] and lease['rootRunId'] == run_id
            and lease['state'] == 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE'
            and lease['grantId'] == read(grant)['id'] and lease['originalGrantSha256'] == sha(grant)
            and 'HostBuild' in lease['rootStages'] and lease['sdkWillStartBuildNativeDesktop'] is False
            and lease['requireExplicitReturnBeforeSdkResume'] is True, 'Fresh exact HostBuild scope required')
    compiler = summary['compiler']
    require(compiler['version'] == '10.0.401' and sha(Path(compiler['path'])) == compiler['sha256']
            and compiler == read(root / '.local/evidence' / prep['parentRunId'] / 'Build/summary.json')['compiler'], 'Fixed401 compiler differs')
    require(summary['runner'] == reference(Path(__file__).with_name('build-direct-material-hosts.ps1')), 'Executed material builder bytes changed')
    expected_commands = [label + suffix for label in PROJECTS for suffix in ('-restore','-locked-restore','-publish-Release','-publish-Debug')]
    require(Counter(row['label'] for row in summary['commands']) == Counter(expected_commands), 'Incomplete material build scope')
    for row in summary['commands']:
        require(row['exitCode'] == 0 and row == read(stage / (row['label'] + '-exit.json')), 'Material command lacks actual terminal0')
        start = read(stage / (row['label'] + '-start.json'))
        require(start['pid'] > 0 and start['coordinatorPid'] > 0, 'Actual build process receipt missing')
        for key in ('stdout','stderr'):
            path = Path(row[key])
            require(path.parent == stage and sha(path) == row[key + 'Sha256'], 'Material command log changed')
            require(not re.search(r'\b(?:warning|error)\s+(?:[A-Z]+\d+|:)', path.read_text(encoding='utf-8-sig'), re.I), 'Material command warned or failed')
    require(Counter((r['label'],r['configuration']) for r in summary['hosts']) ==
            Counter((label,config) for label in PROJECTS for config in ('Release','Debug')), 'Exactly four actual material builds required')
    sdk = read(Path(prep['parentPreparation']['path']))['sdk']
    for row in summary['hosts']:
        config = next(c for c in prep['configurations'] if c['configuration'] == row['configuration'])
        output = Path(prep['build']) / 'hosts' / row['label'] / row['configuration']
        project = Path(prep['source']) / PROJECTS[row['label']]
        require(Path(row['output']) == output and Path(row['project']) == project
                and Path(row['candidate']) == Path(config['app']) and row['expectedManifest'] == config['expectedManifest'], 'Material host escaped exact source/output/parent')
        require(Path(row['lock']['path']) == project.parent / 'packages.lock.json'
                and sha(Path(row['lock']['path'])) == row['lock']['sha256'], 'Retained material restore lock changed')
        invocation = read(stage / (row['label'] + '-publish-' + row['configuration'] + '-start.json'))['arguments']
        require(invocation[:2] == ['publish', str(project)] and '--no-restore' in invocation
                and '-p:CandidatePayload=' + config['app'] in invocation
                and '-p:ExpectedManifest=' + config['expectedManifest']['path'] in invocation
                and invocation[invocation.index('-o') + 1] == str(output)
                and invocation[invocation.index('--artifacts-path') + 1] == prep['build'], 'Actual material publish invocation differs')
        verify_material_payload(row['label'], output, Path(config['app']), Path(config['expectedManifest']['path']), sdk)
        verify_frozen_payload(output, row['payload'])
    return dict(schema=1, state='DIRECT_MATERIAL_BOTH_HOST_BUILDS_FIXED401_NOT_RUNTIME', runId=run_id,
                parentRunId=prep['parentRunId'], preparation=reference(evidence / 'material-source-preparation.json'),
                terminal=reference(terminal), hosts=summary['hosts'], originalCases=82, originalFrames=346,
                originalPngBytesRecovered=False, rendererStarted=False, windowStarted=False,
                runtimeGates='Fresh exact MaterialRenderer or material UI scope, actual receipts, current full-image review and original UI operations remain required',
                oldArtifactsAccessed=False, AFComplete=False)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--run-id', required=True); parser.add_argument('--save', action='store_true')
    args = parser.parse_args()
    result = audit(ROOT, args.run_id)
    if args.save:
        save_new(ROOT / '.local/evidence' / args.run_id / 'material-host-build-verification.json', result)
    print(__import__('json').dumps(result))
