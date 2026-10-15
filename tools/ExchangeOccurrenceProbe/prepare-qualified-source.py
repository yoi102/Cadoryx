"""Prepare a local SDK consumer tied to an explicit qualified application freeze."""
from pathlib import Path
from datetime import datetime, timezone
import argparse
import hashlib
import json
import shutil
from xml.sax.saxutils import escape

ROOT = Path(__file__).resolve().parents[2]
sha = lambda p: hashlib.sha256(p.read_bytes()).hexdigest().upper()
read = lambda p: json.loads(p.read_text(encoding='utf-8-sig'))
ref = lambda p: dict(path=str(p), sha256=sha(p))
parser = argparse.ArgumentParser()
parser.add_argument('--application-freeze', type=Path, required=True)
parser.add_argument('--sdk-reception', type=Path, required=True)
parser.add_argument('--stage', type=Path, required=True)
args = parser.parse_args()
freeze_path, reception, stage = (p.resolve() for p in
                                (args.application_freeze, args.sdk_reception, args.stage))
assert all(p.is_relative_to(ROOT / 'artifacts') for p in (freeze_path, reception, stage))
freeze, sdk = read(freeze_path), read(reception)
version = freeze['version']
assert version == sdk['version'] == '8.0.1-preview.91'
assert len(sdk['packages']) == 14
assert {r['name']: r['sha256'] for r in freeze['managed13']} == {r['name']: r['sha256'] for r in sdk['managed13']}
assert {r['name']: r['sha256'] for r in freeze['native62']} == {r['name']: r['sha256'] for r in sdk['native62']}
feed = Path(sdk['feed']).resolve()
assert feed.is_dir()
for row in sdk['packages']:
    assert sha(feed / row['name']) == row['sha256']
assert not stage.exists(), 'Preserve previous source preparation'
stage.mkdir()
consumer = stage / 'consumer'
consumer.mkdir()
sources = []
for name in ('Program.cs', 'MaterialComparison.cs', 'ExchangeOccurrenceProbe.csproj'):
    source, target = Path(__file__).parent / name, consumer / name
    shutil.copyfile(source, target)
    assert sha(source) == sha(target)
    sources.append(dict(source=ref(source), copy=ref(target)))
props = f'''<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><LangVersion>latest</LangVersion><Deterministic>true</Deterministic><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><DisableImplicitLibraryPacksFolder>true</DisableImplicitLibraryPacksFolder><OcctSharpVersion>{version}</OcctSharpVersion></PropertyGroup></Project>'''
(consumer / 'Directory.Build.props').write_text(props, encoding='utf-8')
shutil.copyfile(ROOT / 'global.json', consumer / 'global.json')
feed_xml = escape(str(feed), {'"': '&quot;'})
(consumer / 'NuGet.Config').write_text(f'''<configuration><packageSources><clear/><add key="qualified-local" value="{feed_xml}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><packageSource key="qualified-local"><package pattern="OcctSharp*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping></configuration>''', encoding='utf-8')
observer = Path(__file__).parent / 'freecad_observe.py'
shutil.copyfile(observer, stage / observer.name)
record = dict(recordedUtc=datetime.now(timezone.utc).isoformat(), state='F4_EXACT91_CONSUMER_SOURCE_PREPARED_NOT_COMPILED',
              applicationFreeze=ref(freeze_path), sdkReception=ref(reception), sources=sources, observer=ref(observer),
              files=[ref(p) for p in sorted(consumer.iterdir())], requiredGlobalProperty=f'-p:OcctSharpVersion={version}',
              rootProjectSourceChanged=False, productionSdkChanged=False, compiled=False, nativeRun=False,
              externalCADRun=False, authoredUnitWriterIncluded=False, AFComplete=False)
(stage / 'source-preparation.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
print(f'Exact {version} source prepared; package14 and frozen managed13/native62 hashes match. No compile or runtime.')
