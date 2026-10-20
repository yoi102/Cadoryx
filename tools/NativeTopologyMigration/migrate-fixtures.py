"""Move positive test/diagnostic setup to internal fixtures; preserve all arguments/assertions."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess

ROOT=Path(__file__).resolve().parents[2]
PATTERN=re.compile(rb'\bShapeFactory\.(CreateEdge|CreateWire|CreatePolygonWire|CreatePlanarFace|CreateCircleEdge)\b')


def sha(value):return hashlib.sha256(value).hexdigest().upper()


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--output',type=Path,required=True);args=parser.parse_args()
    assert args.output.is_absolute() and args.output.is_relative_to(Path('G:/proCache/Cadoryx/persistent'))
    assert not args.output.exists(),'Preserve prior source receipt'
    tracked=subprocess.check_output(['git','ls-files'],cwd=ROOT,text=True).splitlines()
    active=[]
    for name in tracked:
        if not name.endswith('.csproj'):continue
        project=Path(name);text=(ROOT/project).read_text('utf-8-sig')
        if name=='Cadoryx.Tests/Cadoryx.Tests.csproj' or project.parts[0] in ('tools','integrations') and '$(OcctSharpVersion)' in text:
            active.append(project)
    helper=ROOT/'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs';changed={};linked=[]
    for project in active:
        matches=[]
        for name in tracked:
            path=Path(name)
            if path.suffix!='.cs' or project.parent not in path.parents:continue
            if any(part in ('drafts','revision2','revision3','revision4') for part in path.parts):continue
            before=(ROOT/path).read_bytes();after,count=PATTERN.subn(rb'NativeTopologyFixtures.\1',before)
            if count:
                assert after.replace(b'NativeTopologyFixtures.',b'ShapeFactory.')==before,'Non-receiver change: '+name
                (ROOT/path).write_bytes(after);matches.append(name)
                changed[name]={'path':name,'calls':count,'before':sha(before),'after':sha(after)}
            elif name in changed:matches.append(name)
        if matches:
            before=(ROOT/project).read_bytes()
            if b'Link="NativePrimitiveFixtures.cs"' in before:continue
            relative=os.path.relpath(helper,ROOT/project.parent).replace('\\','/')
            newline=b'\r\n' if b'\r\n' in before else b'\n'
            item=('  <ItemGroup><Compile Include="'+relative+'" Link="NativePrimitiveFixtures.cs" /></ItemGroup>').encode()+newline
            assert before.count(b'</Project>')==1
            after=before.replace(b'</Project>',item+b'</Project>');(ROOT/project).write_bytes(after)
            linked.append({'path':project.as_posix(),'before':sha(before),'after':sha(after)})
    args.output.parent.mkdir(parents=True,exist_ok=True)
    with args.output.open('x',encoding='utf-8') as stream:
        json.dump({'state':'APP_TEST_DIAGNOSTIC_SOURCE_ONLY_NOT_COMPILE_OR_RUNTIME','changes':list(changed.values()),
                   'linkedProjects':linked,'helper':{'path':str(helper),'sha256':sha(helper.read_bytes())},
                   'argumentsAndAssertionsUnchanged':True,'historicalPinnedProjectsAndDraftsUntouched':True,
                   'newSdkAdoption':'NOT RUN','compile':'NOT RUN','runtime':'NOT RUN'},stream,indent=2)
    print('Receiver-only fixture migrations:',sum(row['calls'] for row in changed.values()),'in',len(changed),'files; extra fixture links:',len(linked))


if __name__=='__main__':main()
