using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using OcctSharp;

namespace Cadoryx.Kernel.Occt;

public static partial class OcctGeometryBridge
{
    private static CadPresentationBounds? InspectNativePresentationBounds(Shape shape)
    {
        var snapshot=ShapePresentationBounds.Inspect(shape);
        if(!snapshot.HasUnboundedExtents)return null;
        var value=new CadPresentationBounds(snapshot.FinitePart is {} box ? Bounds(box) : null,true);
        value.Validate();return value;
    }
}
