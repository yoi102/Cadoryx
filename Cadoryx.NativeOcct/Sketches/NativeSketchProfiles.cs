using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;

internal static class NativeSketchProfiles
{
    private static TopoDS_Wire WithPcurves(TopoDS_Wire source, Handle_Geom_Surface surface, gp_Pln plane, double tolerance)
    {
        using var copy = new BRepBuilderAPI_Copy(source, false, false);
        using var copied = copy.Shape();
        var wire = TopoDSFunctions.Wire(copied);
        try
        {
            using var topology = new BRep_Builder();
            using var location = new TopLoc_Location();
            using var explorer = new TopExp_Explorer(wire, TopAbs_ShapeEnum.TopAbs_EDGE);
            while (explorer.More())
            {
                using var member = explorer.Current();
                using var edge = TopoDSFunctions.Edge(member);
                double first = 0, last = 0;
                using var curve = BRep_Tool.Curve(edge, ref first, ref last);
                Require(double.IsFinite(first) && double.IsFinite(last) && first < last, "Expression edge has invalid finite parameters.");
                using var projection = NativeSketchProjection.Project(curve, plane, first, last, tolerance);
                using var trimmed = Handle_Geom2d_TrimmedCurve.Create(projection, first, last, true, false);
                using var pcurve = trimmed.Share();
                topology.UpdateEdge(edge, pcurve.AsGeom2d_Curve(), surface, location, BRep_Tool.Tolerance(edge));
                topology.Range(edge, surface, location, first, last);
                topology.SameRange(edge, true);
                topology.SameParameter(edge, true);
                explorer.Next();
            }
            return wire;
        }
        catch { wire?.Dispose(); throw; }
    }

    internal static TopoDS_Shape CreateFace(TopoDS_Shape outer, IReadOnlyList<TopoDS_Shape> holes, SketchPlane plane, double tolerance)
    {
        Require(holes.Count <= 255, "Invalid exact expression profile inputs.");
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var nativePlane = plane.BuildNative();
        using var outerWire = TopoDSFunctions.Wire(outer);
        using var planeSurface = Handle_Geom_Plane.Create(nativePlane);
        using var surface = planeSurface.Share();
        using var copiedOuter = WithPcurves(outerWire, surface.AsGeom_Surface(), nativePlane, tolerance);
        using var builder = new BRepBuilderAPI_MakeFace(surface.AsGeom_Surface(), copiedOuter, true);
        foreach (var hole in holes)
        {
            using var wire = TopoDSFunctions.Wire(hole);
            using var copied = WithPcurves(wire, surface.AsGeom_Surface(), nativePlane, tolerance);
            builder.Add(copied);
        }
        Require(builder.IsDone(), "Exact expression face construction did not complete.");
        var face = builder.Face();
        try
        {
            if (!NativeBrep.IsValid(face, true)) throw new InvalidOperationException("Exact expression face is invalid after pcurve construction.");
            return face;
        }
        catch { face?.Dispose(); throw; }
    }

    internal static bool Contains(TopoDS_Shape wire, SketchPoint2d point, double tolerance)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var position = NativeSketchCurve.Point(point);
        using var shape = CreateFace(wire, [], SketchPlane.XY, tolerance);
        using var face = TopoDSFunctions.Face(shape);
        using var world = new gp_Pnt(position.X(), position.Y(), 0);
        using var classifier = new BRepClass_FaceClassifier(face, world, tolerance);
        return classifier.State() == TopAbs_State.TopAbs_IN;
    }
}
