using OcctSharp;
using OcctSharp.OwnedValues;

namespace OcctSharp;

// Internal test/diagnostic geometry only. Never compiled into product assemblies.
internal static class NativePrimitiveFixtures
{
    internal static Shape CreateBox(double x,double y,double z)
    {
        using var maker=BRepPrimAPIMakeBox.Create(x,y,z);
        return maker.Shape();
    }
    internal static Shape CreateSphere(double radius)
    {
        using var maker=BRepPrimAPIMakeSphere.Create(radius);
        return maker.Shape();
    }
    internal static Shape CreateCylinder(double radius,double height)
    {
        using var maker=BRepPrimAPIMakeCylinder.Create(radius,height);
        return maker.Shape();
    }
    internal static Shape CreateCone(double bottomRadius,double topRadius,double height)
    {
        using var maker=BRepPrimAPIMakeCone.Create(bottomRadius,topRadius,height);
        return maker.Shape();
    }
}
