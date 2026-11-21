using Cadoryx.Db;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>Native evaluation of the whole-body edits: uniform scale and splitting by a plane.</summary>
internal static class OcctBodyEdits
{
    public static Shape Scale(Shape source,double factor,Vector3d center)
    {
        using(source)
        {
            using var point=new global::OCCT.gp_Pnt(center.X,center.Y,center.Z);
            using var transform=new global::OCCT.gp_Trsf();transform.SetScale(point,factor);
            // A scale cannot live in a location: copy the geometry.
            using var maker=new global::OCCT.BRepBuilderAPI_Transform(source,transform,true,false);
            if(!maker.IsDone())throw new CadValidationException("The body could not be scaled.");
            return maker.Shape();
        }
    }

    public static Shape Split(Shape source,RigidTransform3d plane,bool keepPositive)
    {
        using(source)
        {
            var origin=plane.Translation;var normal=plane.Rotation.Rotate(Vector3d.UnitZ).Normalized();
            using var at=new global::OCCT.gp_Pnt(origin.X,origin.Y,origin.Z);
            using var direction=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);
            using var surface=new global::OCCT.gp_Pln(at,direction);
            using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(surface);
            using var face=faceMaker.Face();
            var side=origin+normal*(keepPositive?1:-1);
            using var reference=new global::OCCT.gp_Pnt(side.X,side.Y,side.Z);
            using var half=new global::OCCT.BRepPrimAPI_MakeHalfSpace(face,reference);
            using var solid=half.Solid();using var space=new Shape(solid);
            using var common=new global::OCCT.BRepAlgoAPI_Common(source,space);
            using var progress=new global::OCCT.Message_ProgressRange();
            common.Build(progress);
            if(!common.IsDone())throw new CadValidationException("The body could not be split by this plane.");
            var result=common.Shape();
            using var explorer=new global::OCCT.TopExp_Explorer(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,global::OCCT.TopAbs_ShapeEnum.TopAbs_SHAPE);
            if(result.IsNull()||!explorer.More()){result.Dispose();throw new CadValidationException("The plane does not cut this body: one side would be empty.");}
            return result;
        }
    }
}
