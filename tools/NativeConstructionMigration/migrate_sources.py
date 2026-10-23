"""Expand product construction calls; retain reversible test setup substitutions."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess

ROOT=Path(__file__).resolve().parents[2]
PATTERN=re.compile(r'\bShapeFactory\.(CreateCompound|CreateLoft|CreatePipe|Sew)\b')


def sha(data):return hashlib.sha256(data).hexdigest().upper()


def close_call(text,start):
    assert text[start]=='(';depth=0;quote=None;escape=False
    for i in range(start,len(text)):
        char=text[i]
        if quote:
            if escape:escape=False
            elif char=='\\':escape=True
            elif char==quote:quote=None
        elif char in ('"',"'"):quote=char
        elif char=='(':depth+=1
        elif char==')':
            depth-=1
            if depth==0:return i
    raise AssertionError('Unbalanced original construction call')


def compound_lines(argument,prefix,result):
    # This is application orchestration, emitted directly at its existing call site.
    return [
        f'IReadOnlyList<Shape> {prefix}Inputs={argument};',
        f'ArgumentNullException.ThrowIfNull({prefix}Inputs);',
        f'if({prefix}Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");',
        f'using var {prefix}Value=TopoDSCompound.Create();',
        f'using var {prefix}Builder=TopoDSBuilder.Create();',
        f'{prefix}Builder.MakeCompound({prefix}Value);',
        f'using var {prefix}Alias={prefix}Value.AsTopoDSShape();',
        f'foreach(var {prefix}Child in {prefix}Inputs)',
        '{',
        f'    if({prefix}Child is null)throw new ArgumentException("A shape collection contains null.","shapes");',
        f'    {prefix}Builder.Add({prefix}Alias,{prefix}Child);',
        '}',
        result+f'{prefix}Value.ToShape();',
        f'{prefix}Alias.Dispose();{prefix}Value.Dispose();{prefix}Builder.Dispose();',
    ]


def product_source(before):
    text=before.decode('utf-8-sig');newline='\r\n' if '\r\n' in text else '\n';changes=[]
    for number,match in enumerate(PATTERN.finditer(text),1):
        assert match.group(1)=='CreateCompound','Only Compound is an admitted product composition here'
        opening=match.end();assert text[opening]=='(';closing=close_call(text,opening)
        end=closing+1;assert text[end]==';','Nested product expression needs explicit review'
        line_start=text.rfind('\n',0,match.start())+1
        start=max(line_start,text.rfind(';',line_start,match.start())+1)
        left=text[start:match.start()];indent=re.match(r'[ \t]*',text[line_start:])[0]
        prefix='construction108_'+str(number);assert prefix not in text
        simple=re.fullmatch(r'\s*(?:(using\s+var|var)\s+)?(\w+)\s*=\s*',left)
        conditional=re.fullmatch(r'\s*(using\s+var|var)\s+(\w+)\s*=\s*(starts\.Length==1\?starts\[0\]\.Clone\(\)|pieces\.Count==1\?pieces\[0\]\.Clone\(\)):',left)
        argument=text[opening+1:closing]
        if simple:
            declaration=(simple[1]+' ') if simple[1] else ''
            lines=compound_lines(argument,prefix,declaration+simple[2]+'=')
        else:
            assert conditional,'Unreviewed construction statement: '+left
            declaration,name,choice=conditional.groups();condition,single=choice.split('?')
            lines=[f'Shape {prefix}Result;',f'if({condition}){prefix}Result={single};','else','{']
            lines+=['    '+line for line in compound_lines(argument,prefix,prefix+'Result=')]
            lines+=['}',declaration+' '+name+'='+prefix+'Result;']
        leading=newline if start!=line_start else ''
        replacement=leading+indent+(newline+indent).join(lines)
        tail=text[end+1:text.find('\n',end+1) if '\n' in text[end+1:] else len(text)]
        if tail.strip():replacement+=newline+indent
        changes.append({'start':start,'end':end+1,'before':text[start:end+1],'after':replacement,'argument':argument})
    after=text
    for row in reversed(changes):after=after[:row['start']]+row['after']+after[row['end']:]
    added_using=False
    if changes and 'using OcctSharp.OwnedValues;' not in text:
        after='using OcctSharp.OwnedValues;'+newline+after;added_using=True
    reversed_text=after
    if added_using:reversed_text=reversed_text[len('using OcctSharp.OwnedValues;'+newline):]
    for row in changes:
        assert reversed_text.count(row['after'])==1
        reversed_text=reversed_text.replace(row['after'],row['before'],1)
    assert reversed_text==text,'Unrelated product bytes changed'
    if before.startswith(b'\xef\xbb\xbf'):after='\ufeff'+after
    return after.encode('utf-8'),changes,added_using


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--apply',action='store_true');args=parser.parse_args()
    assert args.output.is_absolute() and args.output.is_relative_to(Path('G:/proCache/Cadoryx/persistent'))
    assert not args.output.exists(),'Preserve prior source receipt'
    tracked=subprocess.check_output(['git','ls-files'],cwd=ROOT,text=True).splitlines();plans={};products=[]
    for name in tracked:
        if not name.endswith('.cs') or not name.startswith(('Cadoryx.Kernel.Occt/','Cadoryx.Rendering.Occt/','Cadoryx.wpf/')):continue
        before=(ROOT/name).read_bytes()
        if not PATTERN.search(before.decode('utf-8-sig')):continue
        after,changes,added=product_source(before);plans[name]=(before,after)
        products.append({'path':name,'before':sha(before),'after':sha(after),'calls':len(changes),'replacements':changes,'addedOwnedValuesUsing':added})
    helper=ROOT/'tools/NativePrimitiveMigration/NativePrimitiveFixtures.cs';fixtures=[];linked=[]
    active=[]
    for name in tracked:
        if not name.endswith('.csproj'):continue
        p=Path(name);text=(ROOT/p).read_text('utf-8-sig')
        if name=='Cadoryx.Tests/Cadoryx.Tests.csproj' or p.parts[0] in ('tools','integrations') and '$(OcctSharpVersion)' in text:active.append(p)
    for project in active:
        found=False
        for name in tracked:
            p=Path(name)
            if p.suffix!='.cs' or project.parent not in p.parents or any(x in p.parts for x in ('drafts','revision2','revision3','revision4')):continue
            before=(ROOT/p).read_bytes();after,count=re.subn(rb'\bShapeFactory\.(CreateCompound|CreateLoft|CreatePipe|Sew)\b',rb'NativeConstructionFixtures.\1',before)
            if count:
                assert after.replace(b'NativeConstructionFixtures.',b'ShapeFactory.')==before
                plans[name]=(before,after);fixtures.append({'path':name,'before':sha(before),'after':sha(after),'calls':count});found=True
        if found:
            before=(ROOT/project).read_bytes()
            if b'Link="NativePrimitiveFixtures.cs"' in before:continue
            relative=os.path.relpath(helper,ROOT/project.parent).replace('\\','/');newline=b'\r\n' if b'\r\n' in before else b'\n'
            item=('  <ItemGroup><Compile Include="'+relative+'" Link="NativePrimitiveFixtures.cs" /></ItemGroup>').encode()+newline
            assert before.count(b'</Project>')==1;after=before.replace(b'</Project>',item+b'</Project>')
            plans[project.as_posix()]=(before,after);linked.append({'path':project.as_posix(),'before':sha(before),'after':sha(after)})
    # Reflection is diagnostic metadata, not an old recipe invocation.
    name='tools/OcctCapabilityProbe/MulticopyHistoryCapabilityProbe.cs';before,after=plans[name]
    old=b'typeof(ShapeFactory).GetMethod("CreateCompound")!';new=b'typeof(OcctSharp.OwnedValues.TopoDSCompound).GetMethod("ToShape")!'
    assert after.count(old)==1;after=after.replace(old,new);plans[name]=(before,after)
    reflection={'path':name,'beforeExpression':old.decode(),'afterExpression':new.decode(),'before':sha(before),'after':sha(after)}
    next(x for x in fixtures if x['path']==name)['after']=sha(after)
    args.output.mkdir();inputs=[]
    for name,(before,after) in sorted(plans.items()):
        for label,data in [('before',before),('after',after)]:
            target=args.output/label/name;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
        inputs.append({'path':name,'before':sha(before),'after':sha(after)})
    receipt={'state':'CONSTRUCTION108_APP_SOURCE_MIGRATED_NOT_COMPILED' if args.apply else 'CONSTRUCTION108_APP_SOURCE_PLAN_NOT_APPLIED',
        'productChanges':products,'testDiagnosticChanges':fixtures,'linkedProjects':linked,'reflection':reflection,'inputs':inputs,
        'argumentsAndAssertionsUnchangedExceptExplicitProductExpansionAndReflection':True,
        'userXamlSha256':sha((ROOT/'Cadoryx.wpf/Views/MainStatusBarView.xaml').read_bytes()),'compile':'NOT RUN','runtime':'NOT RUN'}
    (args.output/'audit.json').write_text(json.dumps(receipt,ensure_ascii=False,indent=2)+'\n')
    if args.apply:
        for name,(before,after) in plans.items():assert (ROOT/name).read_bytes()==before
        for name,(before,after) in plans.items():(ROOT/name).write_bytes(after)
    print(json.dumps({'productCalls':sum(x['calls'] for x in products),'productFiles':len(products),'fixtureCalls':sum(x['calls'] for x in fixtures),'fixtureFiles':len(fixtures),'projectLinks':len(linked),'applied':args.apply}))


if __name__=='__main__':main()
