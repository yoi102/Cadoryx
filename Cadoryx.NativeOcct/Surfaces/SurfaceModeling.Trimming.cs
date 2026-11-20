using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static TopoDS_Shape CreateTrimmedFace(TopoDS_Shape face, SketchProfile2d profile,
        double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(profile);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        var wires = new List<TopoDS_Shape>();
        var local = new List<TopoDS_Wire>();
        try
        {
            void AddLoop(SketchCurveChain2d loop)
            {
                var wire = LiftLoop(face, loop, tolerance);
                try { wires.Add(wire); }
                catch { wire?.Dispose(); throw; }
            }
            AddLoop(profile.Outer);
            foreach (var hole in profile.Holes) AddLoop(hole);
            using var data = FaceData.Create(face);
            if (wires.Count > 10000)
                throw new ArgumentException("A trimmed face requires at most ten thousand wires.", nameof(profile));
            using var inverse = data.Location.Inverted();
            foreach (var wire in wires)
            {
                using var copied = CopySurfaceTopology(wire);
                using var moved = copied.Moved(inverse);
                var member = TopoDSFunctions.Wire(moved);
                try { local.Add(member); }
                catch { member?.Dispose(); throw; }
            }
            using var builder = new BRepBuilderAPI_MakeFace(data.Surface, local[0], true);
            for (int index = 1; index < local.Count; ++index) builder.Add(local[index]);
            if (!builder.IsDone()) throw new ArgumentException("Surface trimming failed.");
            using var built = builder.Face();
            var result = built.Moved(data.Location);
            try
            {
                if (data.Face.Orientation() == TopAbs_Orientation.TopAbs_REVERSED) result.Reverse();
                if (!NativeBrep.IsValid(result))
                    throw new ArgumentException("The UV loops produced an invalid trimmed face.");
                if (result.IsNull()) throw new InvalidOperationException("The surface operation returned null topology.");
                return result;
            }
            catch { result?.Dispose(); throw; }
        }
        finally
        {
            foreach (var wire in local) wire?.Dispose();
            foreach (var wire in wires) wire?.Dispose();
        }
    }

    public static SurfaceRepairResult Repair(TopoDS_Shape shape,
        double tolerance = 1e-7, double maximumTolerance = 1e-3)
        => RepairCore(shape, true, tolerance, maximumTolerance);

    public static SurfaceRepairDiagnostics InspectRepresentations(TopoDS_Shape shape)
    {
        using var inspection = RepairCore(shape, false, 1e-7, 1e-3);
        return inspection.Diagnostics;
    }

    private static SurfaceRepairResult RepairCore(TopoDS_Shape shape, bool perform,
        double tolerance, double maximumTolerance)
    {
        NativeTopology.RequireShape(shape);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        SketchModeling.ValidateTolerance(maximumTolerance, nameof(maximumTolerance));
        if (maximumTolerance < tolerance) throw new ArgumentException("Invalid surface repair controls.");
        var before = InspectSurfaceTopology(shape);
        var result = CopySurfaceTopology(shape);
        try
        {
            if (perform)
            {
                if (!BRepLib.BuildCurves3d(result, tolerance))
                    throw new ArgumentException("Missing 3D curve reconstruction failed.");
                BRepLib.SameParameter(result, tolerance, true);
            }
            var after = InspectSurfaceTopology(result);
            if (after.Tolerance > Math.Max(maximumTolerance, before.Tolerance))
                throw new ArgumentException("Surface repair exceeds the allowed tolerance growth.");
            if (result.IsNull()) throw new InvalidOperationException("The surface operation returned null topology.");
            return new(result, new(before.Valid, after.Valid, before.Edges, after.Edges,
                before.Missing, after.Missing, before.Inconsistent, after.Inconsistent,
                before.Tolerance, after.Tolerance));
        }
        catch { result?.Dispose(); throw; }
    }
}
