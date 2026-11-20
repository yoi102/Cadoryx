using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Sketching;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Tests;

internal static class SketchTestData
{
    internal static CadSketch Empty()=>CadSketch.Create(DefinitionId.New(),"Sketch",RigidTransform3d.Identity);
    internal static CadSketch Rectangle(DefinitionId? part=null)
    {
        var p=new[]{new Point2d(1,2),new(12,1),new(11,7),new(2,9)}.Select(p=>new SketchPoint(SketchEntityId.New(),p)).ToImmutableArray();
        var l=Enumerable.Range(0,4).Select(i=>new SketchLine(SketchEntityId.New(),p[i].Id,p[(i+1)%4].Id)).ToImmutableArray();
        return new(SketchId.New(),part??DefinitionId.New(),"Rectangle",RigidTransform3d.Identity,p,l,[],[
            new FixPointConstraint(SketchConstraintId.New(),p[0].Id,new(0,0)),new HorizontalConstraint(SketchConstraintId.New(),l[0].Id),
            new VerticalConstraint(SketchConstraintId.New(),l[1].Id),new HorizontalConstraint(SketchConstraintId.New(),l[2].Id),new VerticalConstraint(SketchConstraintId.New(),l[3].Id),
            new OffsetXConstraint(SketchConstraintId.New(),p[0].Id,p[1].Id,40),new OffsetYConstraint(SketchConstraintId.New(),p[0].Id,p[3].Id,30)]);
    }
}
