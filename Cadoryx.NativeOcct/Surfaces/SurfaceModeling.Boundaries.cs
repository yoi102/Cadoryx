using OCCT;
using Cadoryx.NativeOcct.Sketches;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static TopoDS_Shape LiftCurve(TopoDS_Shape face, SketchCurve2d curve,
        bool build3d = true, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(curve);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var data = FaceData.Create(face);
        using var basis = curve.BuildNative();
        using var builder = new BRepBuilderAPI_MakeEdge(basis, data.Surface,
            basis.FirstParameter(), basis.LastParameter());
        if (!builder.IsDone()) throw new ArgumentException("The UV curve could not be lifted to an edge.");
        using var edge = builder.Edge();
        if (build3d)
        {
            if (!BRepLib.BuildCurve3d(edge, tolerance))
                throw new ArgumentException("The lifted 3D curve could not be built.");
            BRepLib.SameParameter(edge, tolerance);
        }
        if (curve.Reversed) edge.Reverse();
        var result = edge.Moved(data.Location);
        if (!result.IsNull()) return result;
        result?.Dispose();
        throw new InvalidOperationException("The surface operation returned null topology.");
    }

    public static IReadOnlyList<SurfaceBoundaryLoop> GetBoundaryLoops(TopoDS_Shape face,
        double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var data = FaceData.Create(face);
        using var outer = BRepTools.OuterWire(data.Face);
        using var wires = new TopExp_Explorer(data.Face, TopAbs_ShapeEnum.TopAbs_WIRE);
        var result = new List<SurfaceBoundaryLoop>();
        int loop = 0;
        while (wires.More())
        {
            using var member = wires.Current();
            using var wire = TopoDSFunctions.Wire(member);
            using var explorer = new BRepTools_WireExplorer(wire, data.Face);
            var segments = new List<SurfaceBoundarySegment>();
            while (explorer.More())
            {
                using var edge = explorer.Current();
                using var properties = new GProp_GProps();
                BRepGProp.LinearProperties(edge, properties);
                bool seam = BRep_Tool.IsClosed(edge, data.Face);
                int branch = seam && edge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED ? 1 : 0;
                var definition = GetCurveDefinition(face, edge, branch, tolerance);
                segments.Add(new(definition, properties.Mass(), seam, BRep_Tool.Degenerated(edge)));
                explorer.Next();
            }
            // The original flattened boundary output omits empty wires.
            if (segments.Count != 0)
            {
                double? area = null;
                try
                {
                    area = SketchCurveChain2d.Create(segments.Select(value => value.Definition.Curve).ToArray(),
                        true, tolerance).Measure().SignedArea;
                }
                catch (SketchValidationException)
                {
                    // A non-simple or seam-ambiguous UV loop retains a null area.
                }
                result.Add(new(loop, wire.IsSame(outer), segments, area));
            }
            loop = checked(loop + 1);
            wires.Next();
        }
        return result.AsReadOnly();
    }
}
