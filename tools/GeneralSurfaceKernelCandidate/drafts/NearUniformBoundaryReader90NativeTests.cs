using Cadoryx.NativeOcct;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.Values;
using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests;

public sealed class NearUniformBoundaryReader90NativeTests
{
    [Theory]
    [InlineData(false,0)][InlineData(false,1)][InlineData(false,2)][InlineData(false,3)]
    [InlineData(true,0)][InlineData(true,1)][InlineData(true,2)][InlineData(true,3)]
    public void ActualNearUniformEvaluatorsRetainRawWeightsAndCertifyEveryOccurrence(bool spline,int perturbation)
    {
        double difference=perturbation switch{0=>0,1=>Math.BitIncrement(1d)-1,2=>1e-15,_=>1e-13};
        var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3)
            .Select(v=>new ModelPoint(3*u,2*v,6+.1*u*v))).ToArray();
        var weights=Enumerable.Repeat(1d,9).ToArray();
        // Affect the boundary poles as well as the interior, so the real
        // boundary evaluator is observed rather than only surface metadata.
        weights[1]+=difference;weights[3]+=difference;weights[5]+=difference;weights[7]+=difference;
        var definition=spline?FreeformSurfaceDefinition.BSpline(3,3,poles,[0,1],[3,3],[0,1],[3,3],2,2,weights:weights):
            FreeformSurfaceDefinition.Bezier(3,3,poles,weights);
        using var original=FreeformAuthoring.CreateSurfaceFace(definition);
        using var face=original.Transformed(ShapeTransform.CreateTranslation(100,-50,7));
        var before=BrepReferenceSnapshot.Capture(face).CopyBrepBytes();
        var plane=new Axis3(new(0,0,0),new(0,0,1),new(1,0,0),new(0,1,0));
        var certificates=DirectionalBoundaryCoefficientCertificate90.CertifyAll(face,plane,new(0,0,1));
        Assert.Equal(4,certificates.Count);Assert.All(certificates,c=>Assert.True(c.Certificate.IsProved,c.Certificate.Reason));
        using var owner=DirectionalBoundaryProjections.Project(face,plane,new(0,0,1));
        var observations=new List<object>();
        for(int index=0;index<owner.Occurrences.Count;index++)
        {
            var input=OriginalBoundaryCoefficientReader90.Read(owner,index);
            Assert.NotNull(input.NativeSnapshot.NativeClassifiedRational);
            var raw=input.NativeSnapshot.ActualDenseWeights.ToArray();
            using var curve=owner.CopyCurve(index);using var adaptor=new GeomAdaptorCurve(curve);
            bool projectedRational;double[] projectedWeights;
            if((int)adaptor.OcctGetType()==6)
            {
                using var actual=adaptor.BSpline()!;projectedRational=actual.IsRational();
                projectedWeights=Enumerable.Range(1,actual.NbPoles()).Select(actual.Weight).ToArray();
            }
            else
            {
                Assert.Equal(5,(int)adaptor.OcctGetType());using var actual=adaptor.Bezier()!;
                projectedRational=actual.IsRational();projectedWeights=Enumerable.Range(1,actual.NbPoles()).Select(actual.Weight).ToArray();
            }
            Assert.Equal(raw,input.LocalCoefficients.Poles.Select(p=>p.Weight));
            Assert.Equal(raw,owner.GetOriginalLocalCoefficients(index).ActualDenseWeights);
            observations.Add(new{index,originalClassifiedRational=input.NativeSnapshot.NativeClassifiedRational,
                projectedRational,originalRawWeights=raw,projectedRawWeights=projectedWeights,
                errorBound=certificates[index].Certificate.SquaredErrorUpperBound});
        }
        Assert.Equal(before,BrepReferenceSnapshot.Capture(face).CopyBrepBytes());
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory,$"evaluation-{spline}-{perturbation}.json"),
            JsonSerializer.Serialize(new{spline,perturbation,difference,observations,productFeatureAccepted=false}));
        ReaderNativeObservation.Record();
    }
}
