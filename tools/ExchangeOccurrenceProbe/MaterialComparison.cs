using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using OcctSharp;
using OcctSharp.XdeMetadataWorkspaces;

// Report geometry in native coordinates without assigning cross-file label or
// face identities. A perfect material matching is not an assembly mapping.
internal static class MaterialComparison
{
    private const double VolumeTolerance = 1e-7;
    private const int MaxLeaves = 64;

    internal static object RunControls(string directory)
    {
        if (Directory.Exists(directory)) throw new IOException("Preserve earlier material controls");
        Directory.CreateDirectory(directory);
        using var box = NativePrimitiveFixtures.CreateBox(2, 3, 4);
        using var equalVolumeDifferentShape = NativePrimitiveFixtures.CreateBox(1, 3, 8);
        string Save(string name, params (Shape Shape, double X)[] items)
        {
            using var document = XdeDocument.Create();
            using (var transaction = document.BeginTransaction("Material comparison control"))
            {
                var root = document.AddAssembly(name);
                int ordinal = 0;
                foreach (var item in items)
                {
                    var definition = document.AddShape(item.Shape, name + " definition " + ordinal);
                    using var transform = global::Cadoryx.NativeOcct.NativePlacement.TranslationAndRotation(item.X, 0, 0, 0, 0, 1, 0);
                    using var location = new global::OCCT.TopLoc_Location(transform);
                    document.AddComponent(root, definition, location).Name = name + " instance " + ordinal++;
                }
                if (!transaction.Commit()) throw new InvalidDataException("Control transaction failed");
            }
            string path = Path.Combine(directory, name + ".xbf");
            document.Save(path);
            return path;
        }
        string source = Save("source", (box, 0), (box, 10));
        string reordered = Save("renamed-reordered", (box, 10), (box, 0));
        string shifted = Save("shifted", (box, 1), (box, 11));
        string sameVolume = Save("equal-volume-different-material", (equalVolumeDifferentShape, 0), (equalVolumeDifferentShape, 10));
        string duplicate = Save("duplicate", (box, 0), (box, 0));
        string single = Save("single", (box, 0));
        var reports = new List<object>();
        void Check(string name, string left, string right, bool expected)
        {
            var report = Compare(left, right);
            bool actual = System.Text.Json.JsonSerializer.SerializeToElement(report)
                .GetProperty("nativeCoordinateMaterialMultisetMatches").GetBoolean();
            if (actual != expected) throw new InvalidDataException("Material control failed: " + name);
            reports.Add(new { name, expected, report });
        }
        Check("identical", source, source, true);
        Check("renamed-and-reordered", source, reordered, true);
        Check("shifted-equal-volume", source, shifted, false);
        Check("changed-shape-equal-volume", source, sameVolume, false);
        Check("duplicate-multiplicity", duplicate, single, false);
        return reports;
    }

    internal static object Compare(string leftPath, string rightPath)
    {
        string leftHash = Hash(leftPath), rightHash = Hash(rightPath);
        using var leftDocument = Open(leftPath);
        using var rightDocument = Open(rightPath);
        var left = Collect(leftDocument);
        try
        {
            var right = Collect(rightDocument);
            try
            {
                var pairs = new List<object>();
                var edges = new bool[left.Count, right.Count];
                for (int i = 0; i < left.Count; i++)
                for (int j = 0; j < right.Count; j++)
                {
                    // Failures remain unmeasured; never convert an exception
                    // or a failed Boolean into zero missing material.
                    try
                    {
                        using var missing = left[i].Cut(right[j]);
                        using var added = right[j].Cut(left[i]);
                        double missingVolume = Volume(missing, allowEmpty: true);
                        double addedVolume = Volume(added, allowEmpty: true);
                        bool same = missingVolume <= VolumeTolerance && addedVolume <= VolumeTolerance;
                        edges[i, j] = same;
                        pairs.Add(new { leftObservation = i, rightObservation = j,
                            status = same ? "WithinTolerance" : "Different", missingVolume, addedVolume });
                    }
                    catch (Exception error)
                    {
                        pairs.Add(new { leftObservation = i, rightObservation = j,
                            status = "NotComparable", error = error.GetType().FullName, error.Message });
                    }
                }
                int matched = MaximumMatching(edges);
                if (Hash(leftPath) != leftHash || Hash(rightPath) != rightHash)
                    throw new InvalidDataException("Input changed during material observation");
                return new
                {
                    left = new { path = Path.GetFullPath(leftPath), sha256 = leftHash, leaves = left.Count,
                        declaredMetersPerUnit = Unit(leftDocument) },
                    right = new { path = Path.GetFullPath(rightPath), sha256 = rightHash, leaves = right.Count,
                        declaredMetersPerUnit = Unit(rightDocument) },
                    pairs, matchedOccurrences = matched,
                    nativeCoordinateMaterialMultisetMatches = left.Count > 0 && left.Count == right.Count && matched == left.Count,
                    absoluteVolumeTolerance = VolumeTolerance,
                    geometryToPhysicalUnitCorrespondenceProved = false,
                    assemblyIdentityMappingProved = false, faceIdentityMappingProved = false,
                    fullInteroperabilityAccepted = false,
                    basis = "All leaf pairs measured by both directed native Boolean differences; one-to-one material matching preserves multiplicity. Names, ordered graph, nearest volume and face indices do not select correspondences. Raw native coordinates only. Matching does not prove hierarchy, sharing, layers, style, PMI, units or persistent identity."
                };
            }
            finally { foreach (var shape in right) shape.Dispose(); }
        }
        finally { foreach (var shape in left) shape.Dispose(); }
    }

    private static XdeDocument Open(string path) =>
        Path.GetExtension(path).Equals(".xbf", StringComparison.OrdinalIgnoreCase)
            ? XdeDocument.Open(path) : XdeDocument.ReadStep(path, new XdeStepReadOptions(ReadGdt: true));

    private static string Hash(string path) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private static double? Unit(XdeDocument document)
    {
        using var metadata = XdeMetadataContext.Bind(document.Projections);
        var unit = metadata.ReadLengthUnit();
        if (!unit.HasDeclaredLengthUnit) return null;
        if (unit.MetersPerUnit is not double scale || !double.IsFinite(scale) || scale <= 0)
            throw new InvalidDataException("Invalid declared document unit");
        return scale;
    }

    private static List<Shape> Collect(XdeDocument document)
    {
        var shapes = new List<Shape>();
        void Add(Shape shape)
        {
            try
            {
                if (shapes.Count >= MaxLeaves) throw new InvalidDataException("Material comparison leaf budget exceeded");
                _ = Volume(shape, allowEmpty: false);
                shapes.Add(shape);
            }
            catch { shape.Dispose(); throw; }
        }
        try
        {
            foreach (var root in document.GetFreeShapes())
            {
                if (!root.IsAssembly) { Add(root.Shape); continue; }
                var occurrences = root.GetOccurrences(recursive: true);
                try
                {
                    if (occurrences.Count > 4096) throw new InvalidDataException("Occurrence budget exceeded");
                    foreach (var item in occurrences)
                        if (!item.IsAssembly) Add(item.GetLocatedShape());
                }
                finally { foreach (var item in occurrences) item.Dispose(); }
            }
            if (shapes.Count == 0) throw new InvalidDataException("No solid leaves to compare");
            return shapes;
        }
        catch { foreach (var shape in shapes) shape.Dispose(); throw; }
    }

    private static double Volume(Shape shape, bool allowEmpty)
    {
        if (!shape.IsValid) throw new InvalidDataException("Invalid Boolean/input shape");
        int solids = shape.CountSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        if (solids == 0)
        {
            if (allowEmpty && shape.FaceCount == 0) return 0;
            throw new InvalidDataException("Non-solid geometry is not a measured empty solid");
        }
        double volume = shape.InspectAdaptiveProperties(InspectionPropertyKind.Volume, 1e-10).Properties.Mass;
        if (!double.IsFinite(volume) || volume <= 0)
            throw new InvalidDataException("Non-positive or non-finite solid volume");
        return volume;
    }

    private static int MaximumMatching(bool[,] edges)
    {
        var owners = Enumerable.Repeat(-1, edges.GetLength(1)).ToArray();
        bool Augment(int left, bool[] visited)
        {
            for (int right = 0; right < owners.Length; right++)
            {
                if (!edges[left, right] || visited[right]) continue;
                visited[right] = true;
                if (owners[right] < 0 || Augment(owners[right], visited))
                { owners[right] = left; return true; }
            }
            return false;
        }
        int matched = 0;
        for (int left = 0; left < edges.GetLength(0); left++)
            if (Augment(left, new bool[owners.Length])) matched++;
        return matched;
    }
}
