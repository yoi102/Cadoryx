"""Bulk raw SWIG handle/algorithm source cutover; no binary verification."""
import json
from pathlib import Path
import re
from inventory import ROOT,sha

DEST=Path('G:/proCache/Cadoryx/persistent/swig-migration-001')
MAKERS={name:name.replace('API','API_') for name in (
 'BRepPrimAPIMakeBox','BRepPrimAPIMakeCylinder','BRepPrimAPIMakeCone','BRepPrimAPIMakeSphere',
 'BRepBuilderAPIMakeEdge','BRepBuilderAPIMakeWire','BRepBuilderAPIMakeFace','BRepBuilderAPIMakePolygon',
 'BRepBuilderAPISewing','BRepOffsetAPIThruSections','BRepOffsetAPIMakePipe')}
MAKERS.update(TopoDSCompound='TopoDS_Compound',TopoDSBuilder='TopoDS_Builder',MessageProgressRange='Message_ProgressRange',
              BRepBuilderAPITransform='BRepBuilderAPI_Transform')

def main():
    before=json.loads((DEST/'before.json').read_text('utf-8'))
    assert not (DEST/'topology-values-batch.json').exists()
    changed=[]
    for row in before['rows']:
        if row['kind']!='.cs':continue
        path=ROOT/row['path'];old=path.read_text('utf-8-sig');new=old
        has_owned='using OcctSharp.OwnedValues;' in old
        for source,target in MAKERS.items():
            pattern=r'\bOcctSharp\.OwnedValues\.'+source+r'\b'
            new=re.sub(pattern,'global::OCCT.'+target,new)
            if has_owned:new=re.sub(r'(?<![\w.])'+source+r'\b','global::OCCT.'+target,new)
            new=new.replace('global::OCCT.'+target+'.Create(', 'new global::OCCT.'+target+'(')
        # Shape is the SWIG TopoDS value, not a facade around an old native handle.
        if re.search(r'\bShape\b',new) and ('using OcctSharp;' in new or 'OcctSharp.Shape' in new):
            new=new.replace('using Shape = OcctSharp.Shape;','using Shape = global::OCCT.TopoDS_Shape;')
            new=re.sub(r'\bOcctSharp\.Shape\b','global::OCCT.TopoDS_Shape',new)
            if not re.search(r'using\s+Shape\s*=',new):new='using Shape = global::OCCT.TopoDS_Shape;\n'+new
            if 'using Cadoryx.NativeOcct;' not in new:new='using Cadoryx.NativeOcct;\n'+new
        # Native value copies preserve TShape, location and orientation. They do
        # not transfer a SafeHandle or reinterpret an OcctSharp native pointer.
        new=re.sub(r'\b(\w+)\.(?:AsTopoDSShape|ToShape)\(\)',r'new global::OCCT.TopoDS_Shape(\1)',new)
        if new!=old:
            previous=sha(path);path.write_text(new,encoding='utf-8',newline='\n')
            changed.append(dict(path=row['path'],before=previous,after=sha(path)))
    with (DEST/'topology-values-batch.json').open('x',encoding='utf-8') as out:
        json.dump(dict(state='RAW_VALUE_SOURCE_CUTOVER_IN_PROGRESS',changes=changed,files=len(changed),
            semanticReviewPending=['Typed topology downcasts','All old inspection/history/selection DTO and algorithms','XDE/viewer/persistence protocols','Primitive call arguments that used old copied structs'],
            oldSdkCompatibilityBridge=False,compilation='NOT RUN',tests='NOT RUN',migrationComplete=False),out,indent=2)
    print('Raw topology value/algorithm source batch files:',len(changed))

if __name__=='__main__':main()
