using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static FreeformShapeResult CreatePipeShell(TopoDS_Shape spine,
        IReadOnlyList<TopoDS_Shape> profiles, bool makeSolid = false, bool frenet = false,
        PipeTransition transition = PipeTransition.Transformed, double tolerance = 1e-5,
        int maximumDegree = 8, int maximumSegments = 30)
    {
        NativeTopology.RequireShape(spine);
        ArgumentNullException.ThrowIfNull(profiles);
        if (profiles.Count == 0)
            throw new ArgumentException("A pipe shell requires at least one profile.", nameof(profiles));
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (maximumDegree is < 1 or > 25) throw new ArgumentOutOfRangeException(nameof(maximumDegree));
        if (maximumSegments < 1) throw new ArgumentOutOfRangeException(nameof(maximumSegments));
        if (!Enum.IsDefined(transition)) throw new ArgumentOutOfRangeException(nameof(transition));
        using var wire = TopoDSFunctions.Wire(spine);
        using var pipe = new BRepOffsetAPI_MakePipeShell(wire);
        pipe.SetMode(frenet);
        pipe.SetTransitionMode((BRepBuilderAPI_TransitionMode)transition);
        pipe.SetTolerance(tolerance, tolerance, 0.01);
        pipe.SetMaxDegree(maximumDegree);
        pipe.SetMaxSegments(maximumSegments);
        pipe.SetForceApproxC1(true);
        foreach (var profile in profiles)
        {
            NativeTopology.RequireShape(profile);
            pipe.Add(profile, false, true);
        }
        if (!pipe.IsReady())
            throw new InvalidOperationException("The pipe-shell definition is not ready.");
        pipe.Build();
        if (!pipe.IsDone() || makeSolid && !pipe.MakeSolid())
            throw new InvalidOperationException("OCCT pipe-shell construction did not complete.");
        var result = pipe.Shape();
        try
        {
            if (result.IsNull())
                throw new InvalidOperationException("OCCT pipe-shell construction did not complete.");
            var diagnostics = new FreeformDiagnostics((int)pipe.GetStatus(), profiles.Count + 1,
                1, 0, 0, 0, NativeBrep.IsValid(result), BRep_Tool.IsClosed(result),
                0, 0, 0, pipe.ErrorOnSurface());
            return new FreeformShapeResult(result, diagnostics);
        }
        catch { result?.Dispose(); throw; }
    }

    public static FreeformShapeResult CreateLoft(IReadOnlyList<TopoDS_Shape> sections,
        bool makeSolid = false, bool ruled = false, bool smoothing = true,
        FreeformContinuity continuity = FreeformContinuity.C2,
        int maximumDegree = 8, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (sections.Count < 2)
            throw new ArgumentException("A loft requires at least two sections.", nameof(sections));
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (maximumDegree is < 1 or > 25) throw new ArgumentOutOfRangeException(nameof(maximumDegree));
        using var loft = new BRepOffsetAPI_ThruSections(makeSolid, ruled, tolerance);
        loft.CheckCompatibility(true);
        loft.SetSmoothing(smoothing);
        loft.SetContinuity(ToContinuity(continuity));
        loft.SetMaxDegree(maximumDegree);
        loft.SetMutableInput(false);
        for (int index = 0; index < sections.Count; ++index)
        {
            var section = sections[index];
            NativeTopology.RequireShape(section);
            if (section.ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE)
            {
                using var wire = TopoDSFunctions.Wire(section);
                loft.AddWire(wire);
            }
            else if (section.ShapeType() == TopAbs_ShapeEnum.TopAbs_VERTEX &&
                (index == 0 || index == sections.Count - 1))
            {
                using var vertex = TopoDSFunctions.Vertex(section);
                loft.AddVertex(vertex);
            }
            else
                throw new ArgumentException("Loft sections must be wires, with optional endpoint vertices.", nameof(sections));
        }
        loft.Build();
        if (!loft.IsDone())
            throw new InvalidOperationException("OCCT controlled loft did not complete.");
        var result = loft.Shape();
        try
        {
            if (result.IsNull())
                throw new InvalidOperationException("OCCT controlled loft did not complete.");
            var diagnostics = new FreeformDiagnostics((int)loft.GetStatus(), sections.Count,
                1, 0, 0, 0, NativeBrep.IsValid(result), BRep_Tool.IsClosed(result), 0, 0, 0, 0);
            return new FreeformShapeResult(result, diagnostics);
        }
        catch { result?.Dispose(); throw; }
    }
}
