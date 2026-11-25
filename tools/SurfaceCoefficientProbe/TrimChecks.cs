using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

internal static class TrimChecks
{
    public static IReadOnlyList<object> Run()
    {
        var rows = new List<object>();
        foreach (bool spline in new[] { false, true })
        {
            var poles = Enumerable.Range(0, 3).SelectMany(u => Enumerable.Range(0, 3)
                .Select(v => new ModelPoint(10 * u / 2d, 10 * v / 2d, 6 + .2 * u * v))).ToArray();
            var definition = spline
                ? FreeformSurfaceDefinition.BSpline(3, 3, poles, [0, 1], [3, 3], [0, 1], [3, 3], 2, 2)
                : FreeformSurfaceDefinition.Bezier(3, 3, poles);
            using var basis = FreeformAuthoring.CreateSurfaceFace(definition, 1e-7);
            using var before = TopologySnapshot.Create(basis);
            var profile = SketchProfile2d.Create(Rectangle(.1, .9), [Rectangle(.4, .6)], 1e-7);
            using var trimmed = SurfaceModeling.CreateTrimmedFace(basis, profile, 1e-7);
            var loops = SurfaceModeling.GetBoundaryLoops(trimmed, 1e-7);
            var states = SurfaceModeling.ClassifyMany(trimmed,
                [new(.2, .2), new(.5, .5), new(.05, .5), new(.4, .5)], 1e-7);
            if (loops.Count != 2 || loops.Count(l => l.IsOuter) != 1 ||
                loops.Any(l => l.Segments.Count != 4 || l.SignedUvArea is null ||
                    l.Segments.Any(s => !s.Definition.IsExactGeometry)) ||
                !states.SequenceEqual(new[] { SurfaceDomainState.Inside, SurfaceDomainState.Outside,
                    SurfaceDomainState.Outside, SurfaceDomainState.Boundary }) ||
                !trimmed.GetValidationReport(true, true).IsValid)
                throw new InvalidOperationException("Original complete trim loops or native classification differ.");
            using var after = TopologySnapshot.Create(basis);
            if (before.Fingerprint != after.Fingerprint) throw new InvalidOperationException("Trim modified source.");
            rows.Add(new { spline, loops, states, sourceUnchanged = true,
                allBoundaryDefinitionsExact = true, finiteProfileCoverageProved = false });
        }
        return rows;
    }

    private static SketchCurveChain2d Rectangle(double first, double last)
    {
        SketchPoint2d[] points = [new(first, first), new(last, first), new(last, last), new(first, last)];
        return SketchCurveChain2d.Create(Enumerable.Range(0, 4)
            .Select(i => SketchCurve2d.Segment(points[i], points[(i + 1) % 4])).ToArray(), true, 1e-7);
    }
}
