"""Prepare the existing finite-domain diagnostics for the qualified local90 package."""
from pathlib import Path
import hashlib
import json
import shutil
from xml.sax.saxutils import escape

ROOT=Path(__file__).resolve().parents[2]
read=lambda p:json.loads(p.read_text(encoding='utf-8-sig'))
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest().upper()
ref=lambda p:dict(path=str(p),sha256=sha(p))
reception=ROOT/'artifacts/d8-sdk90-reception1/sdk-reception.json'
sdk=read(reception)
assert sdk['state']=='FINAL90_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN'
assert sdk['version']=='8.0.1-preview.90'
for row in sdk['packages']:assert sha(Path(sdk['feed'])/row['name'])==row['sha256']
stage=ROOT/'artifacts/d8-local90-domain-probe1';assert not stage.exists()
stage.mkdir();work=stage/'workspace';work.mkdir()
inputs=[]
for name in ('Program.cs','TrimChecks.cs','LimitedChecks.cs'):
    source=Path(__file__).parent/name
    text=source.read_text(encoding='utf-8-sig')
    if name=='Program.cs':
        assert text.count('sdk = "8.0.1-preview.88"')==1
        text=text.replace('sdk = "8.0.1-preview.88"','sdk = "8.0.1-preview.90"')
    target=work/name;target.write_text(text,encoding='utf-8')
    inputs.append(dict(source=ref(source),copy=ref(target),versionReportLiteralOnly=name=='Program.cs'))
shutil.copyfile(ROOT/'global.json',work/'global.json')
project=(Path(__file__).parent/'SurfaceCoefficientProbe.csproj').read_text(encoding='utf-8-sig')
assert project.count('[8.0.1-preview.88]')==1
(work/'SurfaceCoefficientProbe.csproj').write_text(project.replace('[8.0.1-preview.88]','[8.0.1-preview.90]'),encoding='utf-8')
feed=escape(sdk['feed'],{'"':'&quot;'})
(work/'NuGet.Config').write_text(f'<configuration><packageSources><clear/><add key="exact90" value="{feed}"/><add key="nuget.org" value="https://api.nuget.org/v3/index.json"/></packageSources><packageSourceMapping><packageSource key="exact90"><package pattern="OcctSharp*"/></packageSource><packageSource key="nuget.org"><package pattern="*"/></packageSource></packageSourceMapping></configuration>',encoding='utf-8')
(stage/'preparation.json').write_text(json.dumps(dict(state='EXISTING_DOMAIN_NATIVE_DIAGNOSTIC_PREPARED_EXACT90_NOT_COMPILED',reception=ref(reception),inputs=inputs,files=[ref(p) for p in sorted(work.iterdir())],limitedCases=8,limitedAssertionsAndTolerancesUnchanged=True,diagnosticFailureRowsAreNotAcceptance=True,compiled=False,productAccepted=False,AFComplete=False),indent=2)+'\n')
print('Original finite-domain eight-case diagnostic frozen for exact90; no compilation or native execution.')
