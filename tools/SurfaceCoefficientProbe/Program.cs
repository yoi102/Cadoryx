using Cadoryx.NativeOcct;
using OcctSharp;
using System.Text.Json;

if (args.Length != 1) throw new ArgumentException("Provide a fresh result path.");
if (File.Exists(args[0])) throw new InvalidOperationException("Preserve previous results.");
var poles = Enumerable.Range(0, 3).SelectMany(u => Enumerable.Range(0, 3)
    .Select(v => new ModelPoint(u, v, 6 + .1 * u * v))).ToArray();
var rows = new List<object>();
foreach (double difference in new[] { Math.BitIncrement(1d) - 1, 1e-15, 1e-13, 1e-8 })
{
    double[] weights = Enumerable.Repeat(1d, poles.Length).ToArray();
    weights[4] += difference;
    var author = FreeformSurfaceDefinition.Bezier(3, 3, poles, weights);
    using var face = FreeformAuthoring.CreateSurfaceFace(author, 1e-7);
    var actual = FreeformAuthoring.GetSurfaceDefinition(face);
    rows.Add(new { difference, authoredWeights = author.Weights, actualWeights = actual.Weights,
        weightsPreserved = author.Weights.SequenceEqual(actual.Weights),
        authoredRationalFlag = author.IsRational, actualRationalFlag = actual.IsRational });
}
var locationRows = new List<object>();
foreach (bool spline in new[] { false, true })
foreach (bool locationOnly in new[] { false, true })
{
    var definition = spline
        ? FreeformSurfaceDefinition.BSpline(3, 3, poles, [0, 1], [3, 3], [0, 1], [3, 3], 2, 2)
        : FreeformSurfaceDefinition.Bezier(3, 3, poles);
    using var original = FreeformAuthoring.CreateSurfaceFace(definition, 1e-7);
    using var before = TopologySnapshot.Create(original);
    using var transform = global::Cadoryx.NativeOcct.NativePlacement.TranslationAndRotation(11, -7, 23, 0, 1, 0, Math.PI / 2);
    using var location = new global::OCCT.TopLoc_Location(transform);
    using var located = locationOnly ? original.Located(location) : original.Transformed(transform);
    var copied = FreeformAuthoring.GetSurfaceDefinition(located);
    var expected = poles.Select(p => new ModelPoint(p.Z + 11, p.Y - 7, -p.X + 23)).ToArray();
    double poleError = copied.Poles.Select((p, i) => Distance(p, expected[i])).Max();
    var localSample = SurfaceModeling.Evaluate(original, new(.31, .67), tolerance: 1e-7).Point;
    var actualSample = SurfaceModeling.Evaluate(located, new(.31, .67), tolerance: 1e-7).Point;
    double sampleError = Distance(actualSample, new(localSample.Z + 11, localSample.Y - 7, -localSample.X + 23));
    using var after = TopologySnapshot.Create(original);
    if (poleError > 1e-7 || sampleError > 1e-7 || before.Fingerprint != after.Fingerprint)
        throw new InvalidOperationException("Surface coefficients are not bound to transformed native geometry.");
    locationRows.Add(new { spline, locationOnly, poleError, sampleError, sourceUnchanged = true,
        nativeGeometryAndCoefficientFrameMatched = true });
}
var trimRows = TrimChecks.Run();
var limitedRows = LimitedChecks.Run();
var nativeModules = System.Diagnostics.Process.GetCurrentProcess().Modules
    .Cast<System.Diagnostics.ProcessModule>()
    .Where(m => string.Equals(Path.GetDirectoryName(m.FileName), Path.Combine(AppContext.BaseDirectory, "occt"), StringComparison.OrdinalIgnoreCase))
    .Select(m => new { name = m.ModuleName, path = m.FileName,
        sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(m.FileName))) }).ToArray();
File.WriteAllText(args[0], JsonSerializer.Serialize(new { sdk = "8.0.1-preview.88", rows, locationRows, trimRows, limitedRows,
    nativeModules,
    diagnosisOnly = true, productFeatureAccepted = false }, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine("Actual near-uniform surface coefficient observations recorded.");

static double Distance(ModelPoint a, ModelPoint b) => Math.Sqrt(
    Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));
