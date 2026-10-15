using Cadoryx.Kernel.Occt.SurfaceProof;
using Xunit;
namespace Cadoryx.Tests;
public sealed class EvaluationBasisTests
{
 static BoundaryCurveCoefficients Curve(double weight)=>new(2,[0,0,0,1,1,1],[new(0,0,0),new(1,2,0,weight),new(2,0,0)]);
 static BoundaryProjectionCoefficientCertificate Prove(BoundaryCurveCoefficients a,bool ar,BoundaryCurveCoefficients b,bool br)=>BoundaryEvaluationBasisProof.Certify(a,ar,b,br,new(0,0,0),new(0,0,1),new(0,0,1),0,1);
 [Theory][InlineData(false,false)][InlineData(true,true)][InlineData(false,true)][InlineData(true,false)]
 public void NearUniformRawWeightsKeepEffectiveEvaluationAndRawDataSeparate(bool sourceRational,bool projectedRational)
 {
  var source=Curve(Math.BitIncrement(1));var target=Curve(Math.BitIncrement(1));
  var proof=Prove(source,sourceRational,target,projectedRational);
  Assert.True(proof.IsProved,proof.Reason);Assert.Equal(Math.BitIncrement(1),source.Poles[1].Weight);Assert.Equal(Math.BitIncrement(1),target.Poles[1].Weight);
 }
 [Theory][InlineData(false,true)][InlineData(true,false)]
 public void LargeEffectiveBasisChangeCannotPassFromMatchingRawWeights(bool sourceRational,bool projectedRational)
 {var curve=Curve(2);Assert.False(Prove(curve,sourceRational,curve,projectedRational).IsProved);}
 [Fact] public void IgnoredInvalidRawWeightsStillReject(){var curve=Curve(-1);Assert.False(Prove(curve,false,curve,false).IsProved);}
 [Fact] public void DifferentFullBasisStillRejects(){var curve=Curve(1);Assert.False(Prove(curve,false,curve with{ExpandedKnots=[0,0,0,2,2,2]},false).IsProved);}
}
