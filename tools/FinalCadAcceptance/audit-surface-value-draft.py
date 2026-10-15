"""Freeze the managed draft sources and exact SDK payload without claiming native use."""
from pathlib import Path
from datetime import datetime, timezone
import hashlib
import json
import shutil

ROOT = Path(__file__).resolve().parents[2]
stage = ROOT / 'artifacts/d8-general-surface-1'
read = lambda path: json.loads(path.read_text(encoding='utf-8-sig'))
sha = lambda path: hashlib.sha256(path.read_bytes()).hexdigest().upper()
ref = lambda path: dict(path=str(path.resolve()), sha256=sha(path))
sdk_path = ROOT / 'artifacts/af-sdk88-received-1/sdk-reception.json'
sdk = read(sdk_path)
assert sdk['version'] == '8.0.1-preview.88'
old_path = stage / 'proof-draft1/verification.json'
old = read(old_path)
historical_source = stage / 'proof-source-revision2.cs'
old_source = next(row for row in old['sources'] if row['path'].endswith('SurfaceProjectionProof.cs'))
assert sha(historical_source) == old_source['sha256']
for row in old['runs']:
    preserved = stage / 'original29-binaries' / (row['configuration'].lower()+'.dll')
    assert sha(preserved) == row['assembly']['sha256']
frozen_folder = stage / 'source-snapshot3'
assert not frozen_folder.exists()
frozen_folder.mkdir()
sources = []
for relative in ('proof-draft1/SurfaceProjectionProof.cs', 'proof-draft1/Program.cs', 'proof-draft1/ProjectionProof.csproj',
                 'api-probe1/SurfaceDataReader.cs', 'api-probe1/Program.cs', 'api-probe1/SurfaceApiProbe.csproj', 'api-probe1/NuGet.Config'):
    source = stage / relative
    target = frozen_folder / (sha(source) + source.suffix)
    shutil.copyfile(source, target)
    assert sha(source) == sha(target)
    sources.append(dict(original=ref(source), immutable=ref(target)))
runs = []
for configuration in ('Release', 'Debug'):
    for folder, filename, expected in (('proof-draft1', configuration.lower()+'3.log', 29),
                                       ('api-probe1', configuration.lower()+'2.log', 31)):
        log = stage / folder / filename
        result = json.loads(log.read_text(encoding='utf-8-sig').splitlines()[-1])
        assert result['passed'] == expected and len(result['cases']) == expected
        assert all(case['passed'] for case in result['cases'])
        assert not result['applicationFeatureAccepted']
        if folder == 'api-probe1':
            assert not result['nativeReaderExecuted'] and not result['actualPlanDirectionBound'] and not result['finiteTrimCoverageProved']
            output = stage / folder / 'bin' / configuration / 'net10.0/win-x64'
            assert {path.name: sha(path) for path in output.glob('OcctSharp*.dll')} == {row['name']: row['sha256'] for row in sdk['managed13']}
            assert {path.name: sha(path) for path in (output/'occt').glob('*.dll')} == {row['name']: row['sha256'] for row in sdk['native62']}
            assembly = output / 'SurfaceApiProbe.dll'
        else:
            assert not result['geometryWritten'] and not result['nativeBindingOrFiniteTrimCoverageProved']
            assembly = stage / folder / 'bin' / configuration / 'net10.0/ProjectionProof.dll'
        runs.append(dict(configuration=configuration, suite=folder, passed=expected, log=ref(log), assembly=ref(assembly)))
project = (stage/'api-probe1/SurfaceApiProbe.csproj').read_text(encoding='utf-8-sig')
assert 'ProjectReference' not in project and '8.0.1-preview.88' in project
record = dict(recordedAt=datetime.now(timezone.utc).isoformat(),
              state='SDK88_PUBLIC_SURFACE_VALUE_INTERVAL_DRAFT_BOTH31_AND_ORIGINAL29_PASS_NATIVE_READER_NOT_RUN',
              sdkReception=ref(sdk_path), surfaceApiReception=ref(stage/'sdk-api-reception.json'),
              sources=sources, runs=runs, outputManaged13Native62MatchReceivedPackages=True,
              original29ReceiptWithHistoricalMutableSourceRef=ref(old_path),
              restoredOriginal29Source=ref(historical_source),
              restoredOriginal29Assemblies=[ref(path) for path in sorted((stage/'original29-binaries').glob('*.dll'))],
              nativeReaderCompiled=True, nativeReaderExecuted=False, nativeModulesActuallyObserved=False,
              actualPlanDirectionBound=False, originalDocumentMemberBound=False, finiteTrimCoverageProved=False,
              nativeUntilOrFromUntilConstructed=False, geometryWritten=False, applicationFeatureAccepted=False, AFComplete=False)
target = stage / 'surface-value-verification.json'
assert not target.exists()
target.write_text(json.dumps(record, indent=2)+'\n', encoding='utf-8')
print('Both31 public-value tests + original29 pass; SDK13/62 output bytes exact, immutable inputs preserved; native reader/plan/finite trim NOT RUN.')
