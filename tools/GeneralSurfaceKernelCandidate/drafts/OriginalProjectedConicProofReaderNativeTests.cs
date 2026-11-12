using Cadoryx.NativeOcct;
// Future SDK overlay only; not compiled/run against local91.
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

[Collection("ModelAgentNativeGates")]
public sealed class OriginalProjectedConicProofReaderNativeTests
{
    [Fact]
    public void ActualOriginalCylinderProjectionBindsEveryLineAndConicToItsCompleteRawInterval()
    {
        using var face = SurfaceModeling.CreateAnalyticFace(AnalyticSurfaceKind.Cylinder,
            new(new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)), new(.2, 1.2, 1, 3), 5);
        var before = BrepReferenceSnapshot.Capture(face).CopyBrepBytes();
        using var source = OriginalAnalyticBoundaryContexts.Capture(face, face);
        var plane = new Axis3(new(0, 0, 0), new(0, 0, 1), new(1, 0, 0), new(0, 1, 0));
        using var projection = source.Project(plane, new(1, 0, 2));
        int checkedConics = 0, checkedLines = 0;
        foreach (var item in source.Occurrences.Select((row, index) => (Row: row, Index: index)))
        {
            if (item.Row.Curve.PayloadKind == OriginalBoundaryLocalPayloadKind.Line)
            {
                var line = OriginalProjectedLineProofReader.Read(source, projection, item.Index,
                    new(0, 0, 0), new(0, 0, 1), new(1, 0, 2));
                Assert.Same(item.Row, line.Published.Source);
                Assert.Equal(item.Row.Curve.First, line.ActualProjectedBasis.ExpandedKnots[0]);
                Assert.Equal(item.Row.Curve.Last, line.ActualProjectedBasis.ExpandedKnots[^1]);
                Assert.True(line.Certificate.IsProved);
                checkedLines++;
                continue;
            }
            Assert.Equal(OriginalBoundaryLocalPayloadKind.Conic, item.Row.Curve.PayloadKind);
            var input = OriginalProjectedConicProofReader.Read(source, projection, item.Index,
                new(0, 0, 0), new(0, 0, 1), new(1, 0, 2));
            Assert.Same(item.Row, input.Published.Source);
            Assert.Equal(item.Row.Curve.First, input.MapCertificate.OriginalParameterLaw!.Parameter.First);
            Assert.Equal(item.Row.Curve.Last, input.MapCertificate.OriginalParameterLaw.Parameter.Last);
            Assert.True(input.ProjectionCertificate.IsProved);
            checkedConics++;
        }
        Assert.Equal(2, checkedConics);
        Assert.Equal(2, checkedLines);
        Assert.Equal(before, BrepReferenceSnapshot.Capture(face).CopyBrepBytes());
        using var foreignOwner = OriginalAnalyticBoundaryContexts.Capture(face, face);
        int firstConic = source.Occurrences.Select((row, index) => (row, index))
            .First(item => item.row.Curve.PayloadKind == OriginalBoundaryLocalPayloadKind.Conic).index;
        Assert.Throws<InvalidDataException>(() => OriginalProjectedConicProofReader.Read(foreignOwner, projection, firstConic,
            new(0, 0, 0), new(0, 0, 1), new(1, 0, 2)));
    }
}
