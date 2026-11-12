using Cadoryx.NativeOcct;
// Real-owner contract source for the future qualified overlay; NOT included in
// local91 tests. Do not replace this with fabricated detached 'exact' records.
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;
using Xunit;

namespace Cadoryx.Tests;

[Collection("ModelAgentNativeGates")]
public sealed class OriginalConicBoundaryProofReaderNativeTests
{
    [Fact]
    public void ActualCylinderIsoOccurrencesRetainOriginalRadiiRangesAndDetachedLaw()
    {
        using var face = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,
            new(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)), new(.2, 1.2, 1, 3), 5);
        var before = BrepReferenceSnapshot.Capture(face).CopyBrepBytes();
        var owner = OriginalAnalyticBoundaryContexts.Capture(face, face);
        try
        {
            var rows = owner.Occurrences.Select((row, index) => (Row: row, Index: index))
                .Where(item => item.Row.Curve.PayloadKind == OriginalBoundaryLocalPayloadKind.Conic).ToArray();
            Assert.Equal(2, rows.Length);
            var inputs = rows.Select(item => OriginalConicBoundaryProofReader.Read(owner, item.Index)).ToArray();
            foreach (var input in inputs)
            {
                Assert.Same(owner.Occurrences[input.Index], input.Source);
                Assert.Same(owner.ContextSnapshot, input.Context);
                Assert.Equal(5d, input.Source.ConicParameters!.MajorRadius);
                Assert.Equal(5d, input.Source.ConicParameters.MinorRadius);
                Assert.Equal(input.Source.Curve.First, input.OriginalWorldLaw.Parameter.First);
                Assert.Equal(input.Source.Curve.Last, input.OriginalWorldLaw.Parameter.Last);
                Assert.True(HarmonicBoundaryProjectionProof.CertifyRegularity(input.OriginalWorldLaw).IsProved);
            }
            Assert.Equal(before, BrepReferenceSnapshot.Capture(face).CopyBrepBytes());
            owner.Dispose();
            Assert.Throws<ObjectDisposedException>(() => owner.CopySourceFace());
            // Reading detached data is allowed, but it is not a live native
            // projected owner or a material/parameter-map certificate.
            foreach (var input in inputs)
                Assert.Equal(input.OriginalWorldLaw, OriginalConicBoundaryProofReader.Read(owner, input.Index).OriginalWorldLaw);
        }
        finally { owner.Dispose(); }
    }
}
