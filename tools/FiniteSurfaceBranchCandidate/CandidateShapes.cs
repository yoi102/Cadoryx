using Shape = global::OCCT.TopoDS_Shape;
namespace Cadoryx.Kernel.Occt;

// The two constructions the candidates took from the retired SDK's shape factory, as generated native makers.
internal static class CandidateShapes
{
    internal static Shape CreateBox(double width,double depth,double height)
    {
        using var maker=new global::OCCT.BRepPrimAPI_MakeBox(width,depth,height);
        return maker.Shape();
    }

    internal static Shape CreateCompound(IReadOnlyList<Shape> shapes)
    {
        if(shapes.Count==0)throw new ArgumentException("A compound requires at least one shape.",nameof(shapes));
        using var value=new global::OCCT.TopoDS_Compound();using var builder=new global::OCCT.TopoDS_Builder();
        builder.MakeCompound(value);using var alias=new Shape(value);
        foreach(var shape in shapes)builder.Add(alias,shape);
        return new Shape(value);
    }
}
