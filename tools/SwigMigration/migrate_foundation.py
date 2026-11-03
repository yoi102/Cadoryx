"""One source migration batch, with retained preimages; no restore/build/tests."""
import hashlib
import json
from pathlib import Path
import re
import zipfile
from inventory import ROOT,collect,sha

DEST=Path('G:/proCache/Cadoryx/persistent/swig-migration-001')
def main():
    before=json.loads((DEST/'before.json').read_text('utf-8'))
    archive=DEST/'before-authoring.zip'
    assert not archive.exists() and not (DEST/'foundation-batch.json').exists()
    for row in before['rows']:assert sha(ROOT/row['path'])==row['sha256'],row['path']
    with zipfile.ZipFile(archive,'x',compression=zipfile.ZIP_DEFLATED) as output:
        for row in before['rows']:output.write(ROOT/row['path'],row['path'])
    changes=[]
    for row in before['rows']:
        path=ROOT/row['path'];old=path.read_text('utf-8-sig');new=old
        if row['kind']=='.cs':
            for token,replacement in (
                ('GpTrsf.CreatePlaneMirror','global::Cadoryx.NativeOcct.NativePlacement.PlaneMirror'),
                ('GpTrsf.Create','global::Cadoryx.NativeOcct.NativePlacement.TranslationAndRotation'),
                ('GpTrsf.Identity','new global::OCCT.gp_Trsf()'),
                ('GpVec.Create','new global::OCCT.gp_Vec'),
                ('GpDir.Create','new global::OCCT.gp_Dir'),
                ('GpAx1.Create','global::Cadoryx.NativeOcct.NativePlacement.Axis'),
                ('TopLocLocation.Identity','new global::OCCT.TopLoc_Location()'),
                ('TopLocLocation.FromTransform','new global::OCCT.TopLoc_Location')):
                new=re.sub(r'\b(?:OcctSharp\.)?'+re.escape(token)+r'\b',lambda _:replacement,new)
            for old_type,new_type in {'GpTrsf':'gp_Trsf','GpVec':'gp_Vec','GpDir':'gp_Dir','GpAx1':'gp_Ax1','TopLocLocation':'TopLoc_Location'}.items():
                new=re.sub(r'\b(?:OcctSharp\.)?'+old_type+r'\b','global::OCCT.'+new_type,new)
            if new!=old:
                new=new.replace('.ToTransform()', '.Transformation()')
                for variable in ('unit','direction'):
                    new=new.replace(variable+'.Components',f'(X: {variable}.X(), Y: {variable}.Y(), Z: {variable}.Z())')
        elif row['kind']=='.csproj':
            if row['packageReferences']:
                new=re.sub(r'\s*<PackageReference\s+Include="OcctSharp[^"]*"[^>]*/>', '',new)
                relative=Path(__import__('os').path.relpath(ROOT/'Cadoryx.NativeOcct/Cadoryx.NativeOcct.csproj',path.parent)).as_posix()
                new=new.replace('</Project>',f'  <ItemGroup><ProjectReference Include="{relative}" /></ItemGroup>\n</Project>')
            new=re.sub(r'<AssemblyMetadata Include="OcctSharpPackageVersion" Value="[^"]*"\s*/>',
                '<AssemblyMetadata Include="OcctWrapperPackageVersion" Value="$(OcctWrapperVersion)" />',new)
            new=re.sub(r'\s*<OcctSharpVersion>[^<]*</OcctSharpVersion>','',new)
            new=re.sub(r'\s*<Error Condition="[^"\n]*OcctSharpVersion[^"\n]*" Text="[^"]*"\s*/>','',new)
        if new!=old:
            path.write_text(new,encoding='utf-8',newline='\n')
            changes.append(dict(path=row['path'],before=row['sha256'],after=sha(path),kind=row['kind']))
    with (DEST/'foundation-batch.json').open('x',encoding='utf-8') as f:
        json.dump(dict(state='SOURCE_BATCH_IN_PROGRESS_NOT_BUILDABLE_NOT_TESTED',preimage=dict(path=str(archive),sha256=sha(archive)),
            changes=changes,legacyPackageReferencesRemoved=sum(len(r['packageReferences']) for r in before['rows'] if r['kind']=='.csproj'),
            directProjectReferencesAdded=sum(bool(r['packageReferences']) for r in before['rows'] if r['kind']=='.csproj'),
            remainingSourceWork='Topology,modeling,exchange,mesh,visualization,workers,custom proof protocols and consumers. No OcctSharp-backed compatibility layer.',
            compilation='NOT RUN',tests='NOT RUN',migrationComplete=False),f,indent=2);f.write('\n')
    print(json.dumps(dict(sourceFiles=sum(r['kind']=='.cs' for r in changes),projects=sum(r['kind']=='.csproj' for r in changes),changes=len(changes))))

if __name__=='__main__':main()
