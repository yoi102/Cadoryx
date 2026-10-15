"""Prepare an exact90 consumer without changing the root project's SDK dependency."""
from pathlib import Path
import hashlib
import json
import shutil
from xml.sax.saxutils import escape

ROOT=Path(__file__).resolve().parents[2]
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
ref=lambda p:dict(path=str(p),sha256=sha(p))
freeze_path=ROOT/'artifacts/af-final87-16/freeze.json'
freeze=read(freeze_path)
reception=ROOT/'artifacts/d8-sdk90-reception1/sdk-reception.json'
sdk=read(reception)
assert freeze['version']==sdk['version']=='8.0.1-preview.90'
assert sdk['state']=='FINAL90_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN'
assert len(sdk['packages'])==14
for row in sdk['packages']:assert sha(Path(sdk['feed'])/row['name'])==row['sha256']
stage=ROOT/'artifacts/f4-occurrence-external90-1';assert not stage.exists()
stage.mkdir();consumer=stage/'consumer';consumer.mkdir()
sources=[]
for name in ('Program.cs','MaterialComparison.cs','ExchangeOccurrenceProbe.csproj'):
    source=Path(__file__).parent/name;target=consumer/name
    shutil.copyfile(source,target)
    sources.append(dict(source=ref(source),copy=ref(target)))
# Keep the source .csproj byte-identical. The runner must pass the fixed global
# property on every restore/publish command; locks and actual13/62 are checked
# independently afterwards. The root production dependency remains local89.
(consumer/'Directory.Build.props').write_text('''<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><LangVersion>latest</LangVersion><Deterministic>true</Deterministic><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><DisableImplicitLibraryPacksFolder>true</DisableImplicitLibraryPacksFolder><OcctSharpVersion>8.0.1-preview.90</OcctSharpVersion></PropertyGroup></Project>''',encoding='utf-8')
shutil.copyfile(ROOT/'global.json',consumer/'global.json')
feed=escape(sdk['feed'],{'"':'&quot;'})
(consumer/'NuGet.Config').write_text(f'<configuration><packageSources><clear/><add key="exact90" value="{feed}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><packageSource key="exact90"><package pattern="OcctSharp*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping></configuration>',encoding='utf-8')
observer=Path(__file__).parent/'freecad_observe.py';shutil.copyfile(observer,stage/'freecad_observe.py')
(stage/'source-preparation.json').write_text(json.dumps(dict(state='F4_EXACT90_CONSUMER_SOURCE_PREPARED_NOT_COMPILED',
    applicationFreeze=ref(freeze_path),sdkReception=ref(reception),sources=sources,observer=ref(observer),
    files=[ref(p) for p in sorted(consumer.iterdir())],requiredGlobalProperty='-p:OcctSharpVersion=8.0.1-preview.90',
    rootProjectSourceChanged=False,productionSdkChanged=False,compiled=False,nativeRuntimeStarted=False,
    externalRuntimeStarted=False,useLinkGroupsPlanned=True,AFComplete=False),indent=2)+'\n')
print('Exact90 F4 source consumer frozen; identical source project, mandatory global property90, exact local feed; not compiled.')
