"""Read tracked authoring files only; never traverse legacy artifacts or run SDKs."""
from collections import Counter
from datetime import datetime,timezone
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys

ROOT=Path(__file__).resolve().parents[2]
SUFFIXES={'.cs','.csproj','.props','.targets','.json','.py','.ps1','.txt'}

def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest().upper()

def collect():
    names=subprocess.check_output(['git','ls-files','-z'],cwd=ROOT).decode('utf-8').split('\0')
    rows=[]
    for name in sorted(n for n in names if n):
        p=Path(name)
        if any(part.lower() in {'artifacts','bin','obj','.local'} for part in p.parts):continue
        # Evidence describes historical inputs; migration must not rewrite it.
        if p.parts[0] in {'capability-evidence','docs'} or p.suffix not in SUFFIXES:continue
        path=ROOT/p
        if not path.is_file():continue
        text=path.read_text('utf-8-sig',errors='strict')
        if 'OcctSharp' not in text:continue
        rows.append(dict(path=name,sha256=sha(path),kind=p.suffix,area=p.parts[0],
            explicitNamespaces=sorted(set(re.findall(r'\busing\s+(?:static\s+)?(OcctSharp[\w.]*)\s*;',text))),
            packageReferences=re.findall(r'<PackageReference\s+Include="(OcctSharp[^"]*)"',text),
            mentions=text.count('OcctSharp'),status='PENDING_SOURCE_MIGRATION'))
    return dict(schema=1,recordedUtc=datetime.now(timezone.utc).isoformat(),source='git ls-files;authoring only;no compilation or test execution',
        rows=rows,files=len(rows),byKind=dict(Counter(r['kind'] for r in rows)),byArea=dict(Counter(r['area'] for r in rows)),
        directPackageProjects=sum(r['kind']=='.csproj' and bool(r['packageReferences']) for r in rows),
        filesWithPackageReferenceText=sum(bool(r['packageReferences']) for r in rows),
        uniqueNamespaces=sorted({n for r in rows for n in r['explicitNamespaces']}),
        semanticTypeBindingsMeasured=False,legacyArtifactsAccessed=False,oldEvidenceRewritten=False,
        compilation='NOT RUN_UNTIL_ALL_SOURCE_MIGRATED',runtime='NOT RUN',migrationComplete=False)

if __name__=='__main__':
    report=collect();output=Path(sys.argv[1]);assert output.is_absolute() and output.is_relative_to(Path('G:/proCache/Cadoryx/persistent'))
    output.parent.mkdir(parents=True,exist_ok=True)
    with output.open('x',encoding='utf-8') as f:json.dump(report,f,indent=2,ensure_ascii=False);f.write('\n')
    print(json.dumps({k:report[k] for k in ('files','byKind','directPackageProjects','byArea')},ensure_ascii=False))
