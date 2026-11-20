using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt.SurfaceProof;
using Xunit;

namespace Cadoryx.Tests.Surfaces;

// Detached real native getters exercise mathematical consumption only. These
// tests load no native bridge and establish no owner/material/evaluator proof.
public sealed class HarmonicBoundaryParameterMapProofTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "SurfaceProof", "HarmonicPhaseNativeCoefficients.json");

    public static IEnumerable<object[]> CapturedConics()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Fixture));
        foreach (var set in doc.RootElement.GetProperty("sets").EnumerateArray())
            foreach (var row in set.GetProperty("rows").EnumerateArray())
                yield return [set.GetProperty("configuration").GetString()!, row.GetProperty("name").GetString()!];
    }

    private static JsonElement Row(string configuration = "release-optimized", string name = "oblique-circle")
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Fixture));
        return doc.RootElement.GetProperty("sets").EnumerateArray().Single(set => set.GetProperty("configuration").GetString() == configuration)
            .GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("name").GetString() == name).Clone();
    }

    private static double Number(JsonElement row, string field) => row.GetProperty(field).GetDouble();
    private static double[] Array(JsonElement row, string field) => row.GetProperty(field).EnumerateArray().Select(value => value.GetDouble()).ToArray();
    private static Vector3d Vector(JsonElement row, string field)
    {
        var values = Array(row, field); return new(values[0], values[1], values[2]);
    }
    private static HarmonicParameterInterval Domain(JsonElement row, string field)
    {
        var values = Array(row, field); return new(values[0], values[1]);
    }
    private static HarmonicNativeParameterMap Mapping(JsonElement row)
    {
        var domain = Domain(row, "originalDomain"); double phase = Number(row, "phase");
        return new(phase, domain, Domain(row, "nativeDomain"),
            Interval.Point(domain.First) - Interval.Point(phase), Interval.Point(domain.Last) - Interval.Point(phase),
            Number(row, "endpointParameterBound"), Number(row, "endpointImageBound"),
            Number(row, "wholeParameterMapBound"), Number(row, "wholeMappedImageBound"));
    }
    private static HarmonicBoundaryCoefficients Native(JsonElement row)
    {
        var radii = Array(row, "nativeRadii");
        return HarmonicBoundaryProjectionProof.FromOriginalLocal(Vector(row, "nativeCenter"), Vector(row, "nativeX"), Vector(row, "nativeY"),
            radii[0], radii[1], Domain(row, "nativeDomain"), new(0, 1, [1, 0, 0, 0, 1, 0, 0, 0, 1], new(0, 0, 0)));
    }

    [Theory, MemberData(nameof(CapturedConics))]
    public void ActualCanonicalGettersAndPhaseProveTheCompleteOriginalParameterLaw(string configuration, string name)
    {
        var row = Row(configuration, name); var map = Mapping(row); var native = Native(row);
        var radii = Array(row, "radii"); var translation = Vector(row, "translation");
        // Generic affine-form math from the actual H/scale/T observations;
        // this fixture does not bind an original gp_Trsf Form/owner identity.
        var original = HarmonicBoundaryProjectionProof.FromOriginalLocal(Vector(row, "localCenter"), Vector(row, "localX"), Vector(row, "localY"),
            radii[0], radii[1], map.Original, new(7, Number(row, "scale"), Array(row, "h"), new(translation.X, translation.Y, translation.Z)));
        var lifted = HarmonicBoundaryParameterMapProof.Certify(native, map);
        Assert.True(lifted.IsProved, lifted.Reason);
        Assert.Equal(map.Original, lifted.OriginalParameterLaw!.Parameter);
        Assert.True(HarmonicBoundaryProjectionProof.CertifyRegularity(lifted.OriginalParameterLaw).IsProved);
        var proof = HarmonicBoundaryParameterMapProof.CertifyProjection(original, native, map,
            Vector(row, "planeOrigin"), Vector(row, "planeNormal"), Vector(row, "direction"));
        Assert.True(proof.IsProved, proof.Reason);
        Assert.InRange(proof.WholeParameterSquaredError!.Value.High, 0, 1e-14);
    }

    [Theory]
    [InlineData("phase")][InlineData("nativeFirst")][InlineData("wholeParameter")][InlineData("wholeImage")][InlineData("exactFirst")]
    public void ChangedPhaseRangesOrUnderstatedWholeDomainBoundsReject(string field)
    {
        var row = Row(); var map = Mapping(row);
        map = field switch
        {
            "phase" => map with { Phase = map.Phase + .01 },
            "nativeFirst" => map with { Native = map.Native with { First = map.Native.First + .01 } },
            "wholeParameter" => map with { WholeParameterError = 0 },
            "wholeImage" => map with { WholeImageError = 0 },
            "exactFirst" => map with { ExactMappedFirst = Interval.Point(map.Native.First) },
            _ => throw new ArgumentException(nameof(field))
        };
        Assert.False(HarmonicBoundaryParameterMapProof.Certify(Native(row), map).IsProved);
    }

    [Fact]
    public void EndpointOnlyErrorDoesNotReplaceTheUniformSubtractionBound()
    {
        var row = Row(); var map = Mapping(row);
        Assert.False(HarmonicBoundaryParameterMapProof.Certify(Native(row), map with { WholeParameterError = map.EndpointParameterError }).IsProved);
    }

    [Fact]
    public void FloatingParameterMapErrorConsumesTheSameProjectionTolerance()
    {
        var domain = new HarmonicParameterInterval(-1e9, 1e9);
        var native = new HarmonicBoundaryCoefficients(AnalyticIntervalVector.Point(new(0, 0, 0)),
            AnalyticIntervalVector.Point(new(1, 0, 0)), AnalyticIntervalVector.Point(new(0, 1, 0)), domain);
        var map = new HarmonicNativeParameterMap(0, domain, domain,
            Interval.Point(domain.First) - Interval.Point(0), Interval.Point(domain.Last) - Interval.Point(0), 1, 1, 1, 1);
        Assert.True(HarmonicBoundaryProjectionProof.Certify(native, native, new(0, 0, 0), new(0, 0, 1), new(0, 0, 1)).IsProved);
        Assert.True(HarmonicBoundaryParameterMapProof.Certify(native, map).IsProved);
        Assert.False(HarmonicBoundaryParameterMapProof.CertifyProjection(native, native, map, new(0, 0, 0), new(0, 0, 1), new(0, 0, 1)).IsProved);
    }

    [Theory]
    [InlineData(-2d, -.9092974268256817, -.4161468365471424)]
    [InlineData(-.5d, -.479425538604203, .8775825618903728)]
    [InlineData(0d, 0d, 1d)]
    [InlineData(.5d, .479425538604203, .8775825618903728)]
    [InlineData(2d, .9092974268256817, -.4161468365471424)]
    public void TaylorEnclosuresContainKnownBinary64ReferenceValues(double phase, double sine, double cosine)
    {
        var proof = HarmonicBoundaryParameterMapProof.SinCos(phase);
        Assert.InRange(sine, proof.Sine.Low, proof.Sine.High);
        Assert.InRange(cosine, proof.Cosine.Low, proof.Cosine.High);
    }

    [Theory][InlineData(2.01d)][InlineData(double.NaN)][InlineData(double.PositiveInfinity)]
    public void UnknownOrNonfinitePhaseNeverFallsBackToLibm(double phase)
    {
        var row = Row();
        Assert.False(HarmonicBoundaryParameterMapProof.Certify(Native(row), Mapping(row) with { Phase = phase }).IsProved);
    }
}
