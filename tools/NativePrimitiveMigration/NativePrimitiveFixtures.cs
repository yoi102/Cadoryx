using OcctSharp;
using OcctSharp.OwnedValues;
using System.Collections.Generic;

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

// Positive test/diagnostic topology setup only; never a product SDK adapter.
internal static class NativeTopologyFixtures
{
    internal static Shape CreateEdge(GpPoint start,GpPoint end)
    {
        using var maker=BRepBuilderAPIMakeEdge.Create(new Point3d(start.X,start.Y,start.Z),new Point3d(end.X,end.Y,end.Z));
        return maker.Edge();
    }
    internal static Shape CreateWire(IReadOnlyList<Shape> edges)
    {
        using var maker=BRepBuilderAPIMakeWire.Create();
        foreach(var edge in edges)maker.Add(edge);
        return maker.Wire();
    }
    internal static Shape CreatePolygonWire(IReadOnlyList<GpPoint> points,bool close=false)
    {
        using var maker=BRepBuilderAPIMakePolygon.Create();
        foreach(var point in points)maker.Add(new Point3d(point.X,point.Y,point.Z));
        if(close)maker.Close();
        return maker.Wire();
    }
    internal static Shape CreatePlanarFace(Shape wire)
    {
        using var maker=BRepBuilderAPIMakeFace.Create(wire,false);
        return maker.Face();
    }
    internal static Shape CreateCircleEdge(GpPoint center,GpPoint normal,double radius)
    {
        var axis=ValueOperations.Axis2Operations.Create(new Point3d(center.X,center.Y,center.Z),new Values.Direction3d(normal.X,normal.Y,normal.Z));
        using var maker=BRepBuilderAPIMakeEdge.Create(new Values.Circle3d(axis,radius));
        return maker.Edge();
    }
}
