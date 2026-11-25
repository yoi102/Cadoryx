using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

internal static class LimitedChecks
{
    // These fixtures use the original finite spline face. Native failures are
    // observations; no replacement prism, fitting or Boolean construction path.
    public static IReadOnlyList<object> Run()
    {
        var rows = new List<object>();
        foreach (bool spline in new[] { false, true })
        foreach (bool fromUntil in new[] { false, true })
        foreach (bool hole in new[] { false, true })
        {
            using var basis = NativePrimitiveFixtures.CreateBox(10, 10, 5);
            var faces = basis.GetFaces();
            try
            {
                var support = faces.Single(f => f.GetBoundingBox().Minimum.Z > 4.999);
                var profile = SketchProfile2d.Create(Rectangle(3, 7), hole ? [Rectangle(4, 6)] : [], 1e-7);
                using var start = profile.CreateFace(new(new(0, 0, 5), new(1, 0, 0), new(0, 1, 0)));
                using var stop = Surface(spline, 12);
                using var from = fromUntil ? Surface(spline, 7) : null;
                using var basisBefore = TopologySnapshot.Create(basis);
                using var stopBefore = TopologySnapshot.Create(stop);
                using var fromBefore = from is null ? null : TopologySnapshot.Create(from);
                try
                {
                    using var plan = LimitedFeaturePlan.Create(basis, start, support, new()
                    {
                        Limit = fromUntil ? LocalFeatureLimit.FromUntil : LocalFeatureLimit.Until,
                        AddMaterial = true, Direction = new(0, 0, 1)
                    }, from: from, until: stop);
                    using var built = plan.Build();
                    if (!built.Diagnostics.AlgorithmDone || !built.Diagnostics.ShapeIsValid)
                        throw new InvalidOperationException(built.Diagnostics.Message);
                    var result = built.RequireShape();
                    using var delta = result.Cut(basis);
                    using var vector = new global::OCCT.gp_Vec(0, 0, 20);
                    using var envelope = start.Extrude(vector);
                    using var outside = delta.Cut(envelope);
                    double outsideVolume = Volume(outside);
                    if (outsideVolume > 1e-6) throw new InvalidOperationException("Native material left authored envelope.");
                    double volume = Volume(result);
                    if (!(volume > 500)) throw new InvalidOperationException("Native construction added no material.");
                    double materialArea = hole ? 12 : 16;
                    double expectedVolume = 500 + (fromUntil ? materialArea * 5 :
                        materialArea * 7 + .008 * (400 - (hole ? 100 : 0)));
                    if (Math.Abs(volume - expectedVolume) > 1e-7)
                        throw new InvalidOperationException($"Native volume differs from independent material integral: {volume:R}/{expectedVolume:R}.");
                    if (!fromUntil)
                    {
                        using var startCopy = TopologySnapshot.Create(start);
                        using var independentStart = startCopy.CopyShape();
                        using var startCover = independentStart.Common(delta);
                        if (Math.Abs(Area(startCover) - materialArea) > 1e-7)
                            throw new InvalidOperationException("Native output omits some exact starting material.");
                    }
                    var envelopeFaces = envelope.GetFaces();
                    var deltaFaces = delta.GetFaces();
                    double capArea = 0, fromCapArea = 0;
                    try
                    {
                        foreach (var face in deltaFaces)
                        {
                            double area = Area(face), tolerance = Math.Max(1e-7, area * 1e-9);
                            Shape[] permitted = from is null ? [.. envelopeFaces, stop] : [.. envelopeFaces, stop, from];
                            double uncovered = Uncovered(face, permitted, tolerance);
                            if (uncovered > tolerance)
                                throw new InvalidOperationException($"Native boundary outside original permitted domains: {uncovered:R}.");
                            using var faceCopy = TopologySnapshot.Create(face);
                            using var independentFace = faceCopy.CopyShape();
                            using var stopCopy = TopologySnapshot.Create(stop);
                            using var independentStop = stopCopy.CopyShape();
                            using var common = independentFace.Common(independentStop);
                            double covered = Area(common);
                            if (covered > tolerance)
                            {
                                if (Math.Abs(covered - area) > tolerance)
                                    throw new InvalidOperationException("Original finite stop only partly covers native cap.");
                                capArea += covered;
                            }
                            if (from is not null)
                            {
                                using var fromSnapshot = TopologySnapshot.Create(from);
                                using var independentFrom = fromSnapshot.CopyShape();
                                using var fromCommon = independentFace.Common(independentFrom);
                                double fromCovered = Area(fromCommon);
                                if (fromCovered > tolerance)
                                {
                                    if (Math.Abs(fromCovered - area) > tolerance)
                                        throw new InvalidOperationException("Original finite From only partly covers native start cap.");
                                    fromCapArea += fromCovered;
                                }
                            }
                        }
                        if (capArea <= 1e-8) throw new InvalidOperationException("No entire terminal cap on original finite stop.");
                        if (fromUntil && (fromCapArea <= 1e-8 || Math.Abs(fromCapArea - capArea) > 1e-7))
                            throw new InvalidOperationException("Complete parallel From/Until material domains differ.");
                    }
                    finally
                    {
                        foreach (var face in envelopeFaces) face.Dispose();
                        foreach (var face in deltaFaces) face.Dispose();
                    }
                    using var basisAfter = TopologySnapshot.Create(basis);
                    using var stopAfter = TopologySnapshot.Create(stop);
                    using var fromAfter = from is null ? null : TopologySnapshot.Create(from);
                    if (basisBefore.Fingerprint != basisAfter.Fingerprint || stopBefore.Fingerprint != stopAfter.Fingerprint)
                        throw new InvalidOperationException("Native build changed original inputs.");
                    if (fromBefore?.Fingerprint != fromAfter?.Fingerprint)
                        throw new InvalidOperationException("Native build changed original From face.");
                    var ownedHistory = built.History.Where(h => h.Shape is not null)
                        .Select(h => h.Shape!.Clone()).ToArray();
                    var historyFingerprints = ownedHistory.Select(Fingerprint).ToArray();
                    int copiedHistoryCount = ownedHistory.Length;
                    try
                    {
                        built.Dispose();
                        for (int index = 0; index < ownedHistory.Length; index++)
                            if (Fingerprint(ownedHistory[index]) != historyFingerprints[index])
                                throw new InvalidOperationException("Copied history did not survive original result disposal.");
                    }
                    finally { foreach (var shape in ownedHistory) shape.Dispose(); }
                    rows.Add(new { spline, fromUntil, hole, nativeBuildCompleted = true, volume, expectedVolume, materialArea, outsideVolume,
                        diagnostics = built.Diagnostics,
                        history = built.History.Select(h => new { h.Kind, h.Group, h.Source, h.ResultTopologyIndex,
                            hasOwnedShape = h.Shape is not null,
                            typedSourceProved = h.Source is {} source && Enum.IsDefined(source.Kind) }).ToArray(),
                        sourceUnchanged = true, capArea, fromCapArea, completeNativeBoundaryCoverageChecked = true,
                        originalFiniteFromCoversEntireNativeCaps = fromUntil,
                        copiedHistoryCount, historyCopiesSurvivedResultDisposal = true,
                        originalFiniteStopCoversEntireNativeCaps = true, completePlanarStartCoverageChecked = !fromUntil,
                        completeProfileCoverageProved = false,
                        productFeatureAccepted = false });
                }
                catch (Exception error)
                {
                    rows.Add(new { spline, fromUntil, hole, nativeBuildCompleted = false,
                        error = error.ToString(), productFeatureAccepted = false });
                }
            }
            finally { foreach (var face in faces) face.Dispose(); }
        }
        return rows;
    }

    private static Shape Surface(bool spline, double z)
    {
        var poles = Enumerable.Range(0, 3).SelectMany(u => Enumerable.Range(0, 3)
            .Select(v => new ModelPoint(5 * u, 5 * v, z + .2 * u * v))).ToArray();
        var definition = spline
            ? FreeformSurfaceDefinition.BSpline(3, 3, poles, [0, 1], [3, 3], [0, 1], [3, 3], 2, 2)
            : FreeformSurfaceDefinition.Bezier(3, 3, poles);
        return FreeformAuthoring.CreateSurfaceFace(definition, 1e-7);
    }
    private static SketchCurveChain2d Rectangle(double first, double last)
    {
        SketchPoint2d[] p = [new(first, first), new(last, first), new(last, last), new(first, last)];
        return SketchCurveChain2d.Create(Enumerable.Range(0, 4)
            .Select(i => SketchCurve2d.Segment(p[i], p[(i + 1) % 4])).ToArray(), true, 1e-7);
    }
    private static double Volume(Shape shape) => Math.Abs(
        shape.InspectAdaptiveVolumeProperties(1e-10).Properties.Mass);
    private static string Fingerprint(Shape shape)
    {
        using var snapshot = TopologySnapshot.Create(shape);
        return snapshot.Fingerprint;
    }
    private static double Area(Shape shape)
    {
        if (shape.Kind == global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
            return Math.Abs(shape.InspectAdaptiveProperties(MassPropertyKind.Area, 1e-10).Properties.Mass);
        var faces = shape.GetFaces();
        try { return faces.Sum(Area); }
        finally { foreach (var face in faces) face.Dispose(); }
    }
    private static double Uncovered(Shape face, IReadOnlyList<Shape> permitted, double tolerance)
    {
        using var snapshot = TopologySnapshot.Create(face);
        Shape remainder = snapshot.CopyShape();
        try
        {
            foreach (var domain in permitted)
            {
                using var domainSnapshot = TopologySnapshot.Create(domain);
                using var independentDomain = domainSnapshot.CopyShape();
                var next = remainder.Cut(independentDomain);
                remainder.Dispose(); remainder = next;
                if (Area(remainder) <= tolerance) break;
            }
            return Area(remainder);
        }
        finally { remainder.Dispose(); }
    }
}
