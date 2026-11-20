using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Kernel.Occt;

/// <summary>Unplaced OCCT shapes for the parametric primitive recipes (local frame, Z up).</summary>
public static class OcctPrimitiveShapes
{
    public static global::OCCT.TopoDS_Shape Create(GeometryRecipe recipe)
    {
        recipe.Validate();
        switch(recipe)
        {
            case BoxRecipe b:
                using(var maker=new global::OCCT.BRepPrimAPI_MakeBox(b.X,b.Y,b.Z))return maker.Shape();
            case CylinderRecipe c:
                using(var maker=new global::OCCT.BRepPrimAPI_MakeCylinder(c.Radius,c.Height))return maker.Shape();
            case SphereRecipe s:
                using(var maker=new global::OCCT.BRepPrimAPI_MakeSphere(s.Radius))return maker.Shape();
            case ConeRecipe k:
                using(var maker=new global::OCCT.BRepPrimAPI_MakeCone(k.BottomRadius,k.TopRadius,k.Height))return maker.Shape();
            case TorusRecipe t:
                using(var maker=new global::OCCT.BRepPrimAPI_MakeTorus(t.MajorRadius,t.MinorRadius))return maker.Shape();
            case WedgeRecipe w:
                // OCCT's wedge tapers along its local Y. Map local Y to world +Z (height) and local Z to
                // world -Y, offset by the depth, so the solid spans [0,X]×[0,Y]×[0,Z] and the top face
                // at z=Z spans x∈[0,TopX].
                using(var origin=new global::OCCT.gp_Pnt(0,w.Y,0))
                using(var normal=new global::OCCT.gp_Dir(0,-1,0))
                using(var xDirection=new global::OCCT.gp_Dir(1,0,0))
                using(var axes=new global::OCCT.gp_Ax2(origin,normal,xDirection))
                using(var maker=new global::OCCT.BRepPrimAPI_MakeWedge(axes,w.X,w.Z,w.Y,w.TopX))
                    return maker.Shape();
            default:throw new NotSupportedException("Not a primitive recipe.");
        }
    }
}
