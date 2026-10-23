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

// Positive test/diagnostic construction setup only. Never linked into products.
internal static class NativeConstructionFixtures
{
    internal static Shape CreateCompound(IReadOnlyList<Shape> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if(shapes.Count==0)throw new ArgumentException("A compound requires at least one shape.",nameof(shapes));
        using var value=TopoDSCompound.Create();using var builder=TopoDSBuilder.Create();
        builder.MakeCompound(value);using var alias=value.AsTopoDSShape();
        foreach(var shape in shapes)builder.Add(alias,shape);
        return value.ToShape();
    }
    internal static Shape CreateLoft(IReadOnlyList<Shape> sections,bool makeSolid=false,bool ruled=false,double tolerance=1e-6)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if(sections.Count<2)throw new ArgumentException("A loft requires at least two sections.",nameof(sections));
        using var loft=BRepOffsetAPIThruSections.Create(makeSolid,ruled,tolerance);
        loft.CheckCompatibility(true);
        for(int i=0;i<sections.Count;i++)
        {
            if(sections[i].Kind==ShapeKind.Vertex&&(i==0||i==sections.Count-1))loft.AddVertex(sections[i]);
            else loft.AddWire(sections[i]);
        }
        using var progress=MessageProgressRange.Create();loft.Build(progress);
        if(!loft.IsDone())throw new InvalidOperationException("Diagnostic loft did not complete.");
        return loft.Shape();
    }
    internal static Shape CreatePipe(Shape spine,Shape profile)
    {
        using var pipe=BRepOffsetAPIMakePipe.Create(spine,profile);
        using var progress=MessageProgressRange.Create();pipe.Build(progress);
        if(!pipe.IsDone())throw new InvalidOperationException("Diagnostic pipe did not complete.");
        return pipe.Shape();
    }
    internal static Shape Sew(IReadOnlyList<Shape> shapes,double tolerance=1e-6)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if(shapes.Count==0)throw new ArgumentException("Sewing requires at least one shape.",nameof(shapes));
        using var sewing=BRepBuilderAPISewing.Create(tolerance,true,true,true,false);
        foreach(var shape in shapes)sewing.Add(shape);
        using var progress=MessageProgressRange.Create();sewing.Perform(progress);
        var result=sewing.SewedShape();
        if(result.IsNull){result.Dispose();throw new InvalidOperationException("Diagnostic sewing produced a null result.");}
        return result;
    }
}
