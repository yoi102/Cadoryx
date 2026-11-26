using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Topology;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:ISweepSupportReader
{
    public Task<IReadOnlyList<SweepSupportFace>> ReadSupportFacesAsync(GeometryAssetRef body,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        using var shape=OcctGeometryBridge.ReadShape(body,assets);
        using var members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();global::OCCT.TopExp.MapShapes(shape,members);
        var result=new List<SweepSupportFace>();
        for(int i=1;i<=members.Extent()&&result.Count<256;i++)
        {
            token.ThrowIfCancellationRequested();using var member=members.FindKey(i);
            if(member.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)continue;
            try{var (kind,surface)=OcctSweepSupport.Copy(member);result.Add(new(i-1,kind,surface));}
            catch(CadValidationException){ }
        }
        return (IReadOnlyList<SweepSupportFace>)result;
    },token);
}
