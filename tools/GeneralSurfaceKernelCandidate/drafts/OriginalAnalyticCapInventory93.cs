using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
// Isolated diagnostic source for a qualified candidate consumer, not a product
// admission or replacement for the original27 application lifecycle assertions.
using System.Text.Json;
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.Values;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal static class OriginalAnalyticCapInventory93
{
    // Inspect actual FromUntil cap curves before requesting additional SDK API.
    // In particular, circle-profile / quadric intersections may be splines.
    public static void Run(string output, CancellationToken token = default)
    {
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Preserve prior diagnostic output.");
        Directory.CreateDirectory(output);
        var failures = new List<Exception>();
        foreach (var kind in new[] { AnalyticSurfaceKind.Cylinder, AnalyticSurfaceKind.Sphere })
        {
            token.ThrowIfCancellationRequested();
            string folder = Path.Combine(output, kind.ToString());
            Directory.CreateDirectory(folder);
            try { RunCase(kind, folder, token); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error)
            {
                Save(Path.Combine(folder, "failure.json"), new { kind = kind.ToString(), error = error.ToString(),
                    original27Replayed = false, productAdmitted = false });
                failures.Add(error);
            }
            finally
            {
                if (!File.Exists(Path.Combine(folder, "original-input-state.json")))
                    Save(Path.Combine(folder, "original-input-state.json"), new { state = "NOT_CHECKED", reason = "Fixture creation or original baseline capture did not complete" });
            }
        }
        Save(Path.Combine(output, "summary.json"), new { attemptedFixtures = 2, failedFixtures = failures.Count,
            scope = "Diagnostic inventory only; no proved cap association or product admission", AFComplete = false });
        if (failures.Count != 0) throw new AggregateException("Fresh cap diagnostic fixture failures retained independently.", failures);
    }

    private static void RunCase(AnalyticSurfaceKind kind, string folder, CancellationToken token)
    {
        using var source = ShapeFactory.CreateBox(10, 10, 5);
        var faces = source.GetFaces();
        try
        {
            var support = faces.Single(face => face.GetBoundingBox().Minimum.Z > 4.999999);
            static SketchCurveChain2d Circle(double radius) => SketchCurveChain2d.Create(
                [SketchCurve2d.Circle(new(5, 5), radius)], true, 1e-7);
            using var profile = SketchProfile2d.Create(Circle(2), [Circle(1)], 1e-7)
                .CreateFace(new(new(0, 0, 5), new(1, 0, 0), new(0, 1, 0)));
            using var from = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Plane,
                new(new(0, 0, 7), new(1, 0, 0), new(0, 1, 0)), new(0, 10, 0, 10));
            using var until = kind == AnalyticSurfaceKind.Sphere
                ? SurfaceModeling.CreateAnalyticFace(kind, new(new(5, 5, 18), new(1, 0, 0), new(0, 1, 0)), new(0, Math.Tau, -Math.PI / 2, 0), 6)
                : SurfaceModeling.CreateAnalyticFace(kind, new(new(5, 0, 18), new(1, 0, 0), new(0, 0, -1)), new(0, Math.PI, 0, 10), 6);
            Shape[] originals = [source, profile, from, until];
            var before = originals.Select(shape => BrepReferenceSnapshot.Capture(shape).CopyBrepBytes()).ToArray();
            Exception? operationError = null;
            try
            {
            for (int index = 0; index < originals.Length; index++) Snapshot(folder, "input-" + index, originals[index]);
            try
            {
                using var originalUntil = OriginalAnalyticBoundaryContexts.Capture(until, until);
                Save(Path.Combine(folder, "original-until-descriptor.json"), originalUntil.SurfaceDescriptor);
            }
            catch (Exception error) when (error is OcctException or ArgumentException or InvalidDataException)
            {
                // This optional observation must not prevent the independent
                // native-author diagnostic; no product admission follows it.
                Save(Path.Combine(folder, "original-until-capture-failure.json"), new { error = error.ToString() });
            }
            using var plan = LimitedFeaturePlan.Create(source, profile, support, new()
                { Limit = LocalFeatureLimit.FromUntil, AddMaterial = true, Direction = new(0, 0, 1) }, from: from, until: until);
            using var built = plan.Build();
            Save(Path.Combine(folder, "native-plan.json"), built.Diagnostics);
            if (!built.Diagnostics.AlgorithmDone || !built.Diagnostics.ShapeIsValid)
                throw new InvalidDataException("Fresh diagnostic native FromUntil failed: " + built.Diagnostics.Message);
            var result = built.RequireShape();
            Snapshot(folder, "result", result);
            var resultFaces = result.GetFaces();
            var observations = new List<object>();
            try
            {
                var expected = kind == AnalyticSurfaceKind.Sphere ? global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere : global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder;
                // Family matching alone cannot distinguish an Until cap from
                // cylindrical profile sidewalls. Inventory ALL result faces;
                // keep association explicitly unproved until actual native
                // source-to-result history or complete support proof exists.
                for (int faceIndex = 0; faceIndex < resultFaces.Length; faceIndex++)
                {
                    token.ThrowIfCancellationRequested();
                    var row = InspectResultFace(result, resultFaces[faceIndex], faceIndex, expected, token);
                    Save(Path.Combine(folder, $"result-face-{faceIndex:D3}.json"), row);
                    observations.Add(row);
                }
                if (observations.Count == 0) throw new InvalidDataException("Native result has no faces to inspect.");
            }
            finally { foreach (var face in resultFaces) face.Dispose(); }
            token.ThrowIfCancellationRequested();
            Save(Path.Combine(folder, "inventory.json"), new { kind = kind.ToString(), observations,
                originalStateReceipt = "original-input-state.json", scope = "Fresh result-face inventory only; family hints are not cap attribution; owner/project rejections are retained",
                original27Replayed = false, productAdmitted = false, AFComplete = false });
            }
            catch (Exception error) { operationError = error; throw; }
            finally
            {
                try { ConfirmOriginals(folder, originals, before); }
                catch (Exception proofError)
                {
                    if (operationError is OperationCanceledException) operationError.Data["originalInputCheckFailure"] = proofError.ToString();
                    else if (operationError is not null) throw new AggregateException(operationError, proofError);
                    else throw;
                }
            }
        }
        finally
        {
            foreach (var face in faces) face.Dispose();
            if (!File.Exists(Path.Combine(folder, "original-input-state.json")))
                Save(Path.Combine(folder, "original-input-state.json"), new { state = "NOT_CHECKED", reason = "Original input creation/baseline capture did not complete" });
        }
    }

    private static object InspectResultFace(Shape graph, Shape face, int index, global::OCCT.GeomAbs_SurfaceType expected, CancellationToken token)
    {
        object? descriptor = null, retained = null;
        string? captureError = null, projectionError = null, surfaceError = null, edgeInventoryError = null;
        bool projected = false;
        // Raw retained rows must survive even when adaptation of a degenerate
        // or missing-3D edge cannot produce a GetEdgeCurveSnapshot.
        try
        {
            using var owner = OriginalAnalyticBoundaryContexts.Capture(graph, face);
            descriptor = owner.SurfaceDescriptor;
            retained = owner.Occurrences.Select(row => new { row.Identity, family = row.Curve.PayloadKind.ToString(),
                row.Curve.NativeBasisKind, row.Curve.First, row.Curve.Last }).ToArray();
            token.ThrowIfCancellationRequested();
            try
            {
                using var projection = owner.Project(new(new(0, 0, 5), new(0, 0, 1), new(1, 0, 0), new(0, 1, 0)), new(0, 0, 1));
                projected = projection.Occurrences.Count == owner.Occurrences.Count;
            }
            catch (Exception error) when (error is OcctException or ArgumentException or InvalidDataException)
            { projectionError = error.ToString(); }
        }
        catch (Exception error) when (error is OcctException or ArgumentException or InvalidDataException)
        { captureError = error.ToString(); }
        global::Cadoryx.NativeOcct.FaceGeometry? surface = null;
        try { surface = face.GetFaceSurfaceSnapshot(); }
        catch (Exception error) when (error is OcctException or ArgumentException or InvalidDataException) { surfaceError = error.ToString(); }
        var adapted = new List<object>();
        try
        {
            var edges = face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
            try
            {
                for (int edgeIndex = 0; edgeIndex < edges.Length; edgeIndex++)
                {
                    token.ThrowIfCancellationRequested();
                    try { var range = edges[edgeIndex].GetEdgeCurveSnapshot(); adapted.Add(new { edgeIndex, family = range.CurveType.ToString(), range, orientation = (int)edges[edgeIndex].Orientation }); }
                    catch (Exception error) when (error is OcctException or ArgumentException or InvalidDataException)
                    { adapted.Add(new { edgeIndex, adaptationError = error.ToString() }); }
                }
            }
            finally { foreach (var edge in edges) edge.Dispose(); }
        }
        catch (Exception error) when (error is OcctException or ArgumentException or InvalidDataException) { edgeInventoryError = error.ToString(); }
        return new { resultFaceIndex = index, surface, surfaceError, sameFamilyAsUntil = surface?.SurfaceType == expected,
            descriptor, retained, captureError, projected, projectionError, adapted, edgeInventoryError,
            capAssociation = "UNPROVED", nativeCapHistory = "No proved source-to-result cap association queried; family/indices are observations only" };
    }

    private static void ConfirmOriginals(string folder, Shape[] originals, byte[][] before)
    {
        var checks = new List<object>(); bool unchanged = true;
        for (int index = 0; index < originals.Length; index++)
        {
            try
            {
                bool same = before[index].SequenceEqual(BrepReferenceSnapshot.Capture(originals[index]).CopyBrepBytes());
                checks.Add(new { inputIndex = index, unchanged = same }); unchanged &= same;
            }
            catch (Exception error) { checks.Add(new { inputIndex = index, error = error.ToString() }); unchanged = false; }
        }
        Save(Path.Combine(folder, "original-input-state.json"), new { state = unchanged ? "CHECKED_UNCHANGED" : "CHANGED_OR_CHECK_FAILED", checks });
        if (!unchanged) throw new InvalidDataException("Fresh native inventory changed an original input or could not check it; see original-input-state.json.");
    }

    private static void Snapshot(string folder, string name, Shape shape)
    {
        var snapshot = BrepReferenceSnapshot.Capture(shape);
        using (var stream = new FileStream(Path.Combine(folder, name + "-brep.bytes"), FileMode.CreateNew))
            stream.Write(snapshot.CopyBrepBytes());
        using (var stream = new FileStream(Path.Combine(folder, name + "-references.bytes"), FileMode.CreateNew))
            stream.Write(snapshot.CopyReferenceTable());
    }

    private static void Save(string path, object value)
    {
        using var stream = new FileStream(path, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, value, new JsonSerializerOptions { WriteIndented = true });
    }
}
