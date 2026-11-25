using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Shape = global::OCCT.TopoDS_Shape;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    // The first revision predates this adaptive measure, which the current kernel's two-surface extrusion needs. The candidate itself does not call it.
    private static double FiniteSurfaceMeasure(Shape shape,MassPropertyKind property)
    {
        var parts=shape.GetSubShapes(property==MassPropertyKind.Area?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        try{return parts.Sum(p=>Math.Abs(p.InspectAdaptiveProperties(property,1e-11).Properties.Mass));}
        finally{foreach(var part in parts)part.Dispose();}
    }
}
