using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using static Cadoryx.NativeOcct.Features.NativeContourDiscovery;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

internal static partial class NativeContourFillet
{
    internal static LocalFeatureResult Execute(TopologySnapshot source, IReadOnlyList<FilletContourProgram> programs,
        ContourFilletOptions options, int action, Guid id)
    {
        Require(programs.Count <= 256 && action is >= 0 and <= 2, "Invalid fillet action or program count.");
        using var graph = new NativeFeatureInputGraph([source.Shape]);
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Fillet);
        if (programs.Count == 0)
        {
            result.SetShape(graph.At(0));
            result.Ready = true;
            result.Done = action == 2;
            return result.Publish(id, source.Identity, source.Fingerprint);
        }
        var laws = new NativeScalarLaw?[programs.Count];
        try
        {
            for (int index = 0; index < programs.Count; ++index)
            {
                var definition = programs[index].Law;
                if (definition is null) continue;
                Require(definition.Domain == new LawDomain(0, 1), "Fillet law domain must be normalized to [0,1].");
                laws[index] = definition.BuildNative();
                Require(laws[index]!.LowerBound > 0, "Fillet laws require a positive conservative control bound.");
            }
            foreach (var program in programs)
            {
                using var edge = graph.Subshape(0, program.Seed.Index, TopAbs_ShapeEnum.TopAbs_EDGE);
                foreach (var vertex in program.VertexRadii)
                {
                    using var member = graph.Subshape(0, vertex.Vertex.Index, TopAbs_ShapeEnum.TopAbs_VERTEX);
                    Positive(vertex.Radius, nameof(programs));
                }
            }
            using var algorithm = new BRepFilletAPI_MakeFillet(graph.At(0), (ChFi3d_FilletShape)options.Representation);
            algorithm.SetParams(options.TangentTolerance, options.Tolerance3d, options.Tolerance2d,
                options.Approximation3d, options.Approximation2d, options.Deflection);
            var continuity = options.Continuity switch
            {
                FilletContinuity.C0 => GeomAbs_Shape.GeomAbs_C0,
                FilletContinuity.C1 => GeomAbs_Shape.GeomAbs_C1,
                FilletContinuity.C2 => GeomAbs_Shape.GeomAbs_C2,
                _ => throw new ArgumentOutOfRangeException(nameof(options))
            };
            algorithm.SetContinuity(continuity, options.AngularTolerance);
            var junctions = new Dictionary<int, double>();
            var evidence = new Dictionary<int, RadiusEvidence>();
            for (int index = 0; index < programs.Count; ++index)
            {
                var program = programs[index];
                using var selected = graph.Subshape(0, program.Seed.Index, TopAbs_ShapeEnum.TopAbs_EDGE);
                using var edge = TopoDSFunctions.Edge(selected);
                Require(algorithm.Contour(edge) == 0, "Conflicting radius assignments on one tangent contour.");
                algorithm.Add(edge);
                int contour = algorithm.Contour(edge);
                Require(contour > 0, "The selected edge does not form an eligible fillet contour.");
                NativeScalarLaw? sampled = null;
                try
                {
                    NativeScalarLaw? radiusLaw = laws[index];
                    if (program.ConstantRadius is { } radius)
                    {
                        Positive(radius, nameof(programs));
                        for (int ordinal = 1; ordinal <= algorithm.NbEdges(contour); ++ordinal)
                        {
                            using var member = algorithm.Edge(contour, ordinal);
                            algorithm.SetRadius(radius, contour, member);
                        }
                    }
                    else
                    {
                        if (radiusLaw is null)
                        {
                            var definition = ScalarLawDefinition.Interpolate(program.Samples.Select(sample => sample.Parameter),
                                program.Samples.Select(sample => sample.Radius), 0, 0);
                            sampled = definition.BuildNative();
                            radiusLaw = sampled;
                            Require(radiusLaw.LowerBound > 0, "The sampled radius interpolation has no positive control-hull bound.");
                        }
                        evidence.Add(contour - 1, ApplyLaw(algorithm, contour, radiusLaw, options.Approximation3d));
                    }
                    var assigned = new HashSet<int>();
                    foreach (var anchor in program.VertexRadii)
                    {
                        using var member = graph.Subshape(0, anchor.Vertex.Index, TopAbs_ShapeEnum.TopAbs_VERTEX);
                        using var vertex = TopoDSFunctions.Vertex(member);
                        double parameter = algorithm.RelativeAbscissa(contour, vertex);
                        Require(parameter >= 0, "A constrained vertex is outside its contour.");
                        Require(assigned.Add(anchor.Vertex.Index), "Duplicate vertex-radius constraint.");
                        if (!junctions.TryAdd(anchor.Vertex.Index, anchor.Radius))
                            Require(junctions[anchor.Vertex.Index] == anchor.Radius, "Conflicting radius constraints at a shared contour junction.");
                        if (radiusLaw is not null)
                        {
                            double expected = radiusLaw.Sample(parameter).Value;
                            Require(Math.Abs(expected - anchor.Radius) <= 1e-10 * Math.Max(1, Math.Max(expected, anchor.Radius)),
                                "A vertex radius conflicts with the authored contour law. Edit the law explicitly.");
                        }
                        else algorithm.SetRadius(anchor.Radius, contour, vertex);
                    }
                }
                finally { sampled?.Dispose(); }
            }
            NativeContourDiscovery.Copy(algorithm, graph, programs.Select(program => program.Seed.Index).ToArray(), source.Identity, result);
            result.Ready = true;
            for (int index = 0; index < result.Contours.Count; ++index)
                if (evidence.TryGetValue(result.Contours[index].Index, out var radius))
                    result.Contours[index] = result.Contours[index] with { LawProbeError = radius.Error, LawSampleCount = radius.Samples };
            try
            {
                if (action == 1)
                {
                    Simulate(algorithm, result);
                    result.Message = "Copied circular fillet sections; parameters are circle trims.";
                }
                if (action == 2)
                {
                    algorithm.Build();
                    result.Done = algorithm.IsDone();
                    if (result.Done)
                    {
                        using var shape = algorithm.Shape();
                        result.SetShape(shape);
                        NativeFeatureHistory.Capture(algorithm, graph, result);
                        result.GroupSupport |= LocalFeatureGroupSupport.Patches;
                        int patches = algorithm.NbSurfaces();
                        Require(patches is >= 0 and <= 100000, "Too many fillet surface groups.");
                        for (int patch = 1; patch <= patches; ++patch)
                        {
                            using var faces = algorithm.NewFaces(patch);
                            Require(faces.Size() <= 1000000, "Fillet surface group exceeds the bounded limit.");
                            for (int ordinal = 1; ordinal <= faces.Size(); ++ordinal)
                            {
                                using var face = faces.Value(ordinal);
                                result.Add(face, LocalFeatureHistoryKind.SurfacePatch, group: patch - 1);
                            }
                        }
                        result.Message = "Fillet built; validity and protected acceptance are separate checks.";
                    }
                    else
                    {
                        result.Fail("Fillet build failed; partial topology is diagnostic only.");
                        CopyFaults(algorithm, graph, source.Identity, result);
                    }
                }
            }
            catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true)
            {
                result.Fail(error.Message);
                CopyFaults(algorithm, graph, source.Identity, result);
            }
            return result.Publish(id, source.Identity, source.Fingerprint);
        }
        finally { foreach (var law in laws) law?.Dispose(); }
    }
}
