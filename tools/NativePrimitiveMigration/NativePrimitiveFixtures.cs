using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using OcctSharp;
using OcctSharp.OwnedValues;
using System.Collections.Generic;

namespace OcctSharp;

// Internal test/diagnostic geometry only. Never compiled into product assemblies.
internal static class NativePrimitiveFixtures
{
    internal static Shape CreateBox(double x,double y,double z)
    {
        using var maker=new global::OCCT.BRepPrimAPI_MakeBox(x,y,z);
        return maker.Shape();
    }
    internal static Shape CreateSphere(double radius)
    {
        using var maker=new global::OCCT.BRepPrimAPI_MakeSphere(radius);
        return maker.Shape();
    }
    internal static Shape CreateCylinder(double radius,double height)
    {
        using var maker=new global::OCCT.BRepPrimAPI_MakeCylinder(radius,height);
        return maker.Shape();
    }
    internal static Shape CreateCone(double bottomRadius,double topRadius,double height)
    {
        using var maker=new global::OCCT.BRepPrimAPI_MakeCone(bottomRadius,topRadius,height);
        return maker.Shape();
    }
}

// Positive test/diagnostic topology setup only; never a product SDK adapter.
internal static class NativeTopologyFixtures
{
    internal static Shape CreateEdge(GpPoint start,GpPoint end)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(new Point3d(start.X,start.Y,start.Z),new Point3d(end.X,end.Y,end.Z));
        return maker.Edge();
    }
    internal static Shape CreateWire(IReadOnlyList<Shape> edges)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakeWire();
        foreach(var edge in edges)maker.Add(edge);
        return maker.Wire();
    }
    internal static Shape CreatePolygonWire(IReadOnlyList<GpPoint> points,bool close=false)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakePolygon();
        foreach(var point in points)maker.Add(new Point3d(point.X,point.Y,point.Z));
        if(close)maker.Close();
        return maker.Wire();
    }
    internal static Shape CreatePlanarFace(Shape wire)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,false);
        return maker.Face();
    }
    internal static Shape CreateCircleEdge(GpPoint center,GpPoint normal,double radius)
    {
        var axis=ValueOperations.Axis2Operations.Create(new Point3d(center.X,center.Y,center.Z),new Values.Direction3d(normal.X,normal.Y,normal.Z));
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(new Values.Circle3d(axis,radius));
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
        using var value=new global::OCCT.TopoDS_Compound();using var builder=new global::OCCT.TopoDS_Builder();
        builder.MakeCompound(value);using var alias=new global::OCCT.TopoDS_Shape(value);
        foreach(var shape in shapes)builder.Add(alias,shape);
        return new global::OCCT.TopoDS_Shape(value);
    }
    internal static Shape CreateLoft(IReadOnlyList<Shape> sections,bool makeSolid=false,bool ruled=false,double tolerance=1e-6)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if(sections.Count<2)throw new ArgumentException("A loft requires at least two sections.",nameof(sections));
        using var loft=new global::OCCT.BRepOffsetAPI_ThruSections(makeSolid,ruled,tolerance);
        loft.CheckCompatibility(true);
        for(int i=0;i<sections.Count;i++)
        {
            if(sections[i].Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX&&(i==0||i==sections.Count-1))loft.AddVertex(sections[i]);
            else loft.AddWire(sections[i]);
        }
        using var progress=new global::OCCT.Message_ProgressRange();loft.Build(progress);
        if(!loft.IsDone())throw new InvalidOperationException("Diagnostic loft did not complete.");
        return loft.Shape();
    }
    internal static Shape CreatePipe(Shape spine,Shape profile)
    {
        using var pipe=new global::OCCT.BRepOffsetAPI_MakePipe(spine,profile);
        using var progress=new global::OCCT.Message_ProgressRange();pipe.Build(progress);
        if(!pipe.IsDone())throw new InvalidOperationException("Diagnostic pipe did not complete.");
        return pipe.Shape();
    }
    internal static Shape Sew(IReadOnlyList<Shape> shapes,double tolerance=1e-6)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if(shapes.Count==0)throw new ArgumentException("Sewing requires at least one shape.",nameof(shapes));
        using var sewing=new global::OCCT.BRepBuilderAPI_Sewing(tolerance,true,true,true,false);
        foreach(var shape in shapes)sewing.Add(shape);
        using var progress=new global::OCCT.Message_ProgressRange();sewing.Perform(progress);
        var result=sewing.SewedShape();
        if(result.IsNull){result.Dispose();throw new InvalidOperationException("Diagnostic sewing produced a null result.");}
        return result;
    }
}
