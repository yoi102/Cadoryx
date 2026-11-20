using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Generic;

namespace Cadoryx.NativeFixtures;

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
    internal static Shape CreateEdge(ModelPoint start,ModelPoint end)
    {
        using var first=new global::OCCT.gp_Pnt(start.X,start.Y,start.Z);
        using var last=new global::OCCT.gp_Pnt(end.X,end.Y,end.Z);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(first,last);
        return maker.Edge();
    }
    internal static Shape CreateWire(IReadOnlyList<Shape> edges)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakeWire();
        foreach(var edge in edges)
        {
            using var typedEdge=global::OCCT.TopoDSFunctions.Edge(edge);
            maker.Add(typedEdge);
        }
        return maker.Wire();
    }
    internal static Shape CreatePolygonWire(IReadOnlyList<ModelPoint> points,bool close=false)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakePolygon();
        foreach(var point in points)
        {
            using var native=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z);
            maker.Add(native);
        }
        if(close)maker.Close();
        return maker.Wire();
    }
    internal static Shape CreatePlanarFace(Shape wire)
    {
        using var typedWire=global::OCCT.TopoDSFunctions.Wire(wire);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(typedWire,false);
        return maker.Face();
    }
    internal static Shape CreateCircleEdge(ModelPoint center,ModelPoint normal,double radius)
    {
        using var point=new global::OCCT.gp_Pnt(center.X,center.Y,center.Z);
        using var direction=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);
        using var axis=new global::OCCT.gp_Ax2(point,direction);
        using var circle=new global::OCCT.gp_Circ(axis,radius);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(circle);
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
            if(sections[i].ShapeType()==global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX&&(i==0||i==sections.Count-1))
            {
                using var vertex=global::OCCT.TopoDSFunctions.Vertex(sections[i]);
                loft.AddVertex(vertex);
            }
            else
            {
                using var wire=global::OCCT.TopoDSFunctions.Wire(sections[i]);
                loft.AddWire(wire);
            }
        }
        using var progress=new global::OCCT.Message_ProgressRange();loft.Build(progress);
        if(!loft.IsDone())throw new InvalidOperationException("Diagnostic loft did not complete.");
        return loft.Shape();
    }
    internal static Shape CreatePipe(Shape spine,Shape profile)
    {
        using var wire=global::OCCT.TopoDSFunctions.Wire(spine);
        using var pipe=new global::OCCT.BRepOffsetAPI_MakePipe(wire,profile);
        using var progress=new global::OCCT.Message_ProgressRange();pipe.Build(progress);
        if(!pipe.IsDone())throw new InvalidOperationException("Diagnostic pipe did not complete.");
        return pipe.Shape();
    }
    internal static Shape Sew(IReadOnlyList<Shape> shapes,double tolerance=1e-6)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if(shapes.Count==0)throw new ArgumentException("Sewing requires at least one shape.",nameof(shapes));
        using var sewing=global::OCCT.Handle_BRepBuilderAPI_Sewing.Create(tolerance,true,true,true,false);
        foreach(var shape in shapes)sewing.Add(shape);
        using var progress=new global::OCCT.Message_ProgressRange();sewing.Perform(progress);
        var result=sewing.SewedShape();
        if(result.IsNull()){result.Dispose();throw new InvalidOperationException("Diagnostic sewing produced a null result.");}
        return result;
    }
}
