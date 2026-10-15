using Cadoryx.Kernel.Occt.SurfaceProof;
using Xunit;

namespace Cadoryx.Tests;

public sealed class SurfaceEvaluatorBranchProofTests
{
    [Fact]
    public void GeneralUnequalWeightsKeepOneRationalBasisOnEveryPatch()
    {
        var result=SurfaceEvaluatorBranchProof.Certify(Grid([1,2,3]),true);
        Assert.True(result.IsProved,result.Reason);Assert.False(result.UsesPolynomialBasis);
        Assert.Equal(2,result.Patches.Count);Assert.All(result.Patches,p=>Assert.Equal(SurfacePatchEvaluation.Rational,p.Evaluation));
    }
    [Fact]
    public void ExactUniformPatchCanAdjoinRationalPatchWithoutChangingRationalFunction()
    {
        var result=SurfaceEvaluatorBranchProof.Certify(Grid([1,1,2]),true);
        Assert.True(result.IsProved,result.Reason);Assert.False(result.UsesPolynomialBasis);
        Assert.Equal(SurfacePatchEvaluation.ExactUniformPolynomial,result.Patches[0].Evaluation);
        Assert.Equal(SurfacePatchEvaluation.Rational,result.Patches[1].Evaluation);
    }
    [Fact]
    public void EveryRoundedShortcutUsesOneGlobalPolynomialWithoutDiscardingRawWeights()
    {
        double next=Math.BitIncrement(1);var raw=Grid([1,next,1]);var before=raw.Poles.Select(p=>p.Weight).ToArray();
        var result=SurfaceEvaluatorBranchProof.Certify(raw,true);
        Assert.True(result.IsProved,result.Reason);Assert.True(result.UsesPolynomialBasis);
        Assert.All(result.Patches,p=>Assert.Equal(SurfacePatchEvaluation.RoundedWeightPolynomial,p.Evaluation));
        Assert.Equal(before,raw.Poles.Select(p=>p.Weight));
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void MixedRoundedAndRationalPatchesNeedCrossPatchProofEvenIfBothGlobalJacobiansPass(bool transpose)
    {
        var raw=Grid([1,1,1.01]);raw=raw with{Poles=raw.Poles.Select((p,i)=>i==3?p with{Weight=Math.BitIncrement(1)}:p).ToArray()};
        if(transpose)raw=Transpose(raw);
        Assert.True(SurfaceProjectionProof.Certify(raw).IsProved);
        Assert.True(SurfaceProjectionProof.Certify(raw with{Poles=raw.Poles.Select(p=>p with{Weight=1}).ToArray()}).IsProved);
        var result=SurfaceEvaluatorBranchProof.Certify(raw,true);
        Assert.False(result.IsProved);Assert.Contains("cross-patch",result.Reason);
        Assert.Contains(result.Patches,p=>p.Evaluation==SurfacePatchEvaluation.RoundedWeightPolynomial);
        Assert.Contains(result.Patches,p=>p.Evaluation==SurfacePatchEvaluation.Rational);
        Assert.False(SurfaceEvaluatorBranchProof.CertifyProjection(raw,true).IsProved);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void MixedEvaluatorsWithExactSharedTraceUseBothJacobiansInOneConditioningMap(bool transpose)
    {
        var raw=Grid([1,Math.BitIncrement(1),1.01]);if(transpose)raw=Transpose(raw);
        var result=SurfaceEvaluatorBranchProof.CertifyProjection(raw,true);
        Assert.True(result.IsProved,result.Basis.Reason);Assert.True(result.Basis.RequiresBothBasisProofs);
        Assert.Equal(1,result.Basis.TraceChecks);Assert.True(result.Rational!.IsProved);Assert.True(result.Polynomial!.IsProved);
    }
    [Fact]
    public void ContinuousPatchTracesDoNotProveInjectivityOfAFoldedProjection()
    {
        var raw=Grid([1,Math.BitIncrement(1),1.01]);raw=raw with{Poles=raw.Poles.Select((p,i)=>i>=4?p with{X=0}:p).ToArray()};
        var result=SurfaceEvaluatorBranchProof.CertifyProjection(raw,true);
        Assert.True(result.Basis.IsProved);Assert.False(result.IsProved);
    }
    [Theory][InlineData(false)][InlineData(true)]
    public void QuadraticRepeatedKnotUsesOnlyTheExactNonzeroSharedTrace(bool transpose)
    {
        double[] weights=[1,1,Math.BitIncrement(1),1.01,1.01];
        var raw=new TensorProjection(5,3,2,2,[0,0,0,.5,.5,1,1,1],[0,0,0,1,1,1],
            Enumerable.Range(0,5).SelectMany(u=>Enumerable.Range(0,3).Select(v=>new ProjectedPole(u*.25,v*.5,weights[u]))).ToArray());
        if(transpose)raw=Transpose(raw);
        var result=SurfaceEvaluatorBranchProof.CertifyProjection(raw,true);
        Assert.True(result.IsProved,result.Basis.Reason);Assert.True(result.Basis.RequiresBothBasisProofs);Assert.Equal(1,result.Basis.TraceChecks);
    }
    [Fact]
    public void HigherContinuityKnotRequiresAllSharedRowsRatherThanOneEndpointRow()
    {
        double[] weights=[1,1,Math.BitIncrement(1),1.01];
        var raw=new TensorProjection(4,3,2,2,[0,0,0,.5,1,1,1],[0,0,0,1,1,1],
            Enumerable.Range(0,4).SelectMany(u=>Enumerable.Range(0,3).Select(v=>new ProjectedPole(u/3d,v*.5,weights[u]))).ToArray());
        var result=SurfaceEvaluatorBranchProof.CertifyProjection(raw,true);
        Assert.False(result.IsProved);Assert.False(result.Basis.IsProved);
    }
    [Fact]
    public void OriginalGlobalPolynomialClassificationUsesPolynomialOnEverySpan()
    {
        var result=SurfaceEvaluatorBranchProof.Certify(Grid([1,2,3]),false);
        Assert.True(result.IsProved);Assert.True(result.UsesPolynomialBasis);
        Assert.All(result.Patches,p=>Assert.Equal(SurfacePatchEvaluation.GlobalPolynomial,p.Evaluation));
    }
    [Theory][InlineData(0)][InlineData(-1)][InlineData(double.NaN)][InlineData(double.PositiveInfinity)]
    public void PolynomialClassificationCannotHideInvalidRawWeights(double weight)
        =>Assert.False(SurfaceEvaluatorBranchProof.Certify(Grid([1,weight,1]),false).IsProved);
    [Fact]
    public void DiscontinuousInteriorKnotCannotBeCertifiedAsOneContinuousFunction()
    {
        var raw=Grid([1,1,1]);raw=raw with{UCount=4,UKnots=[0,0,.5,.5,1,1],Poles=[..raw.Poles,..raw.Poles.Take(2)]};
        Assert.False(SurfaceEvaluatorBranchProof.Certify(raw,true).IsProved);
    }
    private static TensorProjection Grid(double[] weights)=>new(3,2,1,1,[0,0,.5,1,1],[0,0,1,1],
        Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,2).Select(v=>new ProjectedPole(u*.5,v,weights[u]))).ToArray());
    private static TensorProjection Transpose(TensorProjection raw)=>new(raw.VCount,raw.UCount,raw.VDegree,raw.UDegree,raw.VKnots,raw.UKnots,
        Enumerable.Range(0,raw.VCount).SelectMany(v=>Enumerable.Range(0,raw.UCount).Select(u=>{
            var p=raw.Poles[u*raw.VCount+v];return p with{X=p.Y,Y=p.X,XBounds=p.YBounds,YBounds=p.XBounds};})).ToArray());
}
