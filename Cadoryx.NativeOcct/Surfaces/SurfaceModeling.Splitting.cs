using OCCT;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static SurfaceSplitResult SplitFaceWithDiagnostics(TopoDS_Shape face,
        IReadOnlyList<TopoDS_Shape> tools)
    {
        NativeTopology.RequireShape(face);
        ArgumentNullException.ThrowIfNull(tools);
        double sourceArea = face.InspectProperties(MassPropertyKind.Area).Mass;
        var result = SplitFace(face, tools);
        try
        {
            return new(result, new(tools.Count, result.CountSubShapes(TopAbs_ShapeEnum.TopAbs_FACE),
                NativeBrep.IsValid(result), sourceArea, result.InspectProperties(MassPropertyKind.Area).Mass));
        }
        catch { result?.Dispose(); throw; }
    }

    public static TopoDS_Shape SplitFace(TopoDS_Shape face, IReadOnlyList<TopoDS_Shape> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        using var data = FaceData.Create(face);
        if (tools.Count is < 1 or > 10000)
            throw new ArgumentException("Face splitting requires edge or wire tools.", nameof(tools));
        using var copied = CopySurfaceTopology(data.Face);
        using var target = TopoDSFunctions.Face(copied);
        using var splitter = new BRepFeat_SplitShape(target);
        foreach (var input in tools)
        {
            NativeTopology.RequireShape(input);
            using var tool = CopySurfaceTopology(input);
            using var explorer = new TopExp_Explorer(tool, TopAbs_ShapeEnum.TopAbs_EDGE);
            while (explorer.More())
            {
                using var member = explorer.Current();
                using var edge = TopoDSFunctions.Edge(member);
                double first = 0, last = 0;
                using var pcurve = BRep_Tool.CurveOnSurface(edge, target, ref first, ref last);
                if (pcurve.IsNull())
                    throw new ArgumentException("Every split edge must have a pcurve on the supporting face.", nameof(tools));
                explorer.Next();
            }
            if (tool.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE)
            {
                using var edge = TopoDSFunctions.Edge(tool);
                splitter.Add(edge, target);
            }
            else if (tool.ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE)
            {
                using var wire = TopoDSFunctions.Wire(tool);
                splitter.Add(wire, target);
            }
            else throw new ArgumentException("A split tool must be an edge or wire.", nameof(tools));
        }
        splitter.Build();
        if (!splitter.IsDone()) throw new ArgumentException("Face splitting failed.");
        var result = splitter.Shape();
        try
        {
            if (!NativeBrep.IsValid(result)) throw new ArgumentException("Face splitting produced invalid topology.");
            if (result.IsNull()) throw new InvalidOperationException("The surface operation returned null topology.");
            return result;
        }
        catch { result?.Dispose(); throw; }
    }
}
