"""Audit actual original82/frame346 results; current image review stays separate."""
from pathlib import Path
import argparse

from prepare_direct_candidate import ROOT, read, reference, require, save_new, sha
from prepare_direct_hosts import ordinary_files
from prepare_direct_material_run import runtime_context, verify
from audit_direct_candidate import audit_payload


def check_result(result, baseline, expected, output, candidate):
    require(result['state'] == 'PASS' and result['passed'] == result['planned'] == 82 and result['failed'] == 0,
            'Original material82 did not pass')
    rows = result['results']
    require([r['name'] for r in rows] == baseline['expectedCaseNames'] and len(rows) == 82,
            'Original ordered82 results differ')
    require(all(r['status'] == 'PASS' and r['error'] is None and r['assets']['Count'] == 0
                and r['assets']['SizeBytes'] == 0 and r['milliseconds'] >= 0 for r in rows),
            'Material case failed or leaked assets')
    require(len(result['managed']) == 30 and len(result['native']) == 62, 'Original30/62 loaded identities required')
    for kind in ('managed','native'):
        target = {r['name']:r['sha256'] for r in expected[kind]}
        actual = result[kind]
        require(len(actual) == len(target) and {r['name'] for r in actual} == set(target), 'Loaded material identity inventory differs')
        for row in actual:
            path = candidate / ('occt' if kind == 'native' else '') / row['name']
            require(Path(row['path']) == path and row['sha256'] == target[row['name']], 'Loaded material path or hash differs')
    frames = result['frames']
    require(len(frames) == 346 and [str(i).zfill(3) + '-' + r['name'] + '.png' for i,r in enumerate(frames,1)] == [r['name'] for r in baseline['frames']],
            'Original ordered346 full frames differ')
    paths = []
    for index,row in enumerate(frames,1):
        path = output / (str(index).zfill(3) + '-' + row['name'] + '.png')
        require(Path(row['path']) == path and (row['width'],row['height']) == (480,320),
                'Frame path escaped owned output or full image dimensions differ')
        paths.append(path)
    return paths


def audit(root, run_id, configuration):
    prep = verify(root, run_id)
    context = runtime_context(root, run_id, configuration)
    folder = root / '.local/evidence' / run_id / configuration
    output = folder / 'runtime-1'
    context_path = folder / 'runtime-context.json'
    require(read(context_path) == context, 'Actual material dependencies changed')
    candidate = Path(context['candidate'])
    assembly = candidate / 'MaterialAuthoringConsumer.dll'
    start_path, terminal_path = folder / 'runtime-1-start.json', folder / 'runtime-1-exit.json'
    start, terminal = read(start_path), read(terminal_path)
    arguments = [str(assembly), str(output)]
    for row in (start, terminal):
        require(row['runId'] == run_id and row['parentRunId'] == prep['parentRunId'] and row['configuration'] == configuration
                and row['pid'] > 0 and row['coordinatorPid'] > 0 and row['arguments'] == arguments
                and Path(row['candidate']) == candidate and Path(row['output']) == output
                and row['compiler'] == context['compiler'] and row['executedAssemblySha256'] == sha(assembly)
                and row['preparationSha256'] == sha(folder.parent / 'material-run-preparation.json')
                and row['runtimeContextSha256'] == sha(context_path)
                and row['runner'] == reference(Path(__file__).with_name('run-direct-material.ps1'))
                and row['originalCases'] == 82 and row['originalFrames'] == 346
                and row['desktopInputStarted'] is False and row['physicalDisplayAcceptance'] is False
                and row['fullImageReview'] == 'PENDING_CURRENT_IMAGE_REVIEW' and row['AFComplete'] is False,
                'Actual material invocation or original conditions differ')
    require(terminal['state'] == 'PROCESS_EXIT0_PENDING_INDEPENDENT_MATERIAL_AND_IMAGE_AUDIT'
            and terminal['exitCode'] == 0 and terminal['pid'] == start['pid'] and terminal['elapsedMs'] >= 0,
            'Material renderer lacks successful actual terminal')
    for name,key in (('runtime-1.log','stdoutSha256'),('runtime-1-stderr.log','stderrSha256')):
        require(sha(folder / name) == terminal[key], 'Actual material log changed')
    lease_path = folder / 'sdk-return.json'; lease = read(lease_path)
    grant = root / '.local/sdk-coordination/analytic-owner-direct-g-grant.json'
    require(sha(lease_path) == start['sdkReturnSha256'] == terminal['sdkReturnSha256']
            and lease['rootRunId'] == run_id and 'MaterialRenderer' in lease['rootStages']
            and lease['state'] == 'EXPLICIT_TEMPORARY_RETURN_TO_CADORYX_CURRENT_CANDIDATE'
            and lease['grantId'] == read(grant)['id'] and lease['originalGrantSha256'] == sha(grant)
            and lease['sdkWillStartBuildNativeDesktop'] is False and lease['requireExplicitReturnBeforeSdkResume'] is True,
            'Fresh exact MaterialRenderer scope required')
    binding_path = folder / 'runtime-1-loaded-native.json'; binding = read(binding_path)
    require(binding['pid'] == terminal['pid'] and binding['observed'] == 62
            and Path(terminal['native']) == binding_path and binding['native'] == binding['modules'],
            'Actual material native62 process observation missing')
    audit_payload(candidate, context['sdk']['managed'], context['sdk']['native'], binding)
    ordinary_files(output)
    result_path = output / 'result.json'; result = read(result_path)
    expected = read(Path(context['expectedManifest']['path']))
    baseline = read(Path(context['baseline']['path']))
    paths = check_result(result, baseline, expected, output, candidate)
    audit_payload(candidate, context['sdk']['managed'], context['sdk']['native'], dict(observed=62, modules=result['native']))
    require(result['expectedSha256'] == sha(candidate / 'expected.json') == context['expectedManifest']['sha256'], 'Executed expected material manifest differs')
    from PIL import Image
    image_rows = []
    for path,row,old in zip(paths,result['frames'],baseline['frames'],strict=True):
        require(sha(path) == row['sha256'], 'Actual whole material frame hash changed')
        with Image.open(path) as image:
            image.load()
            require(image.format == 'PNG' and image.size == (480,320), 'Actual full PNG dimensions differ')
            pixels = image.convert('RGBA').tobytes()
        image_rows.append(dict(name=row['name'], image=reference(path), decodedPixelSha256=__import__('hashlib').sha256(pixels).hexdigest().upper(),
                               historicalPngDigestMatches=row['sha256'] == old['sha256']))
    require({p for p in ordinary_files(output) if p.suffix.lower() == '.png'} == set(paths), 'Unexpected or missing material PNGs')
    return dict(schema=1, state='DIRECT_ORIGINAL82_AND346_CURRENT_FULL_IMAGES_AUDITED_PENDING_VISUAL_REVIEW', runId=run_id,
        parentRunId=prep['parentRunId'], configuration=configuration, start=reference(start_path), terminal=reference(terminal_path),
        result=reference(result_path), actualNative=reference(binding_path), cases=82, frames=346, images=image_rows,
        originalPngBytesRecovered=False, currentWholeImageReview='PENDING_SEPARATE_REVIEW',
        scope='Owned hidden-HWND native framebuffer; production material panel, actual desktop and physical display remain separate',
        providerOutcomes=context['providerOutcomes'], desktopInputStarted=False, physicalDisplayAcceptance=False,
        oldArtifactsAccessed=False, AFComplete=False)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--run-id', required=True); parser.add_argument('--configuration', choices=('Release','Debug'), required=True)
    parser.add_argument('--save', action='store_true'); args = parser.parse_args()
    result = audit(ROOT, args.run_id, args.configuration)
    if args.save:
        save_new(ROOT / '.local/evidence' / args.run_id / args.configuration / 'material-verification.json', result)
    print(__import__('json').dumps(result))
