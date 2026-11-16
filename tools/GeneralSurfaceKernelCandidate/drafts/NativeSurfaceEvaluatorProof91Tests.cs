using Cadoryx.NativeOcct;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using Xunit;

namespace Cadoryx.Tests;

public sealed class NativeSurfaceEvaluatorProof91Tests
{
    [Theory][InlineData(false,false)][InlineData(false,true)][InlineData(true,false)][InlineData(true,true)]
    public void OriginalWeightedMixedEvaluatorRequiresItsExactSharedTrace(bool quadratic,bool unequalTrace)
    {
        int nu=quadratic?5:3,nv=quadratic?3:2,degree=quadratic?2:1,middle=quadratic?2:1;
        var poles=Enumerable.Range(0,nu).SelectMany(u=>Enumerable.Range(0,nv)
            .Select(v=>new ModelPoint(u/(nu-1d),v/(nv-1d),2+.1*u*v))).ToArray();
        double[] row=quadratic?[1,1,Math.BitIncrement(1),1.01,1.01]:[1,Math.BitIncrement(1),1.01];
        var weights=Enumerable.Range(0,nu).SelectMany(u=>Enumerable.Repeat(row[u],nv)).ToArray();
        if(unequalTrace)weights[middle*nv+nv-1]=1;
        var definition=FreeformSurfaceDefinition.BSpline(nu,nv,poles,[0,.5,1],quadratic?[3,2,3]:[2,1,2],
            [0,1],quadratic?[3,3]:[2,2],degree,degree,weights:weights);
        using var original=FreeformAuthoring.CreateSurfaceFace(definition);
        var before=BrepReferenceSnapshot.Capture(original).CopyBrepBytes();
        var proof=NativeSurfaceEvaluatorProof91.Certify(original,new(0,0,1));
        Assert.True(proof.NativeClassifiedRational);Assert.Equal(weights,proof.OriginalWeights);
        Assert.Equal(!unequalTrace,proof.Projection.IsProved);
        if(!unequalTrace)
        {
            Assert.True(proof.Projection.Basis.RequiresBothBasisProofs);Assert.Equal(1,proof.Projection.Basis.TraceChecks);
            Assert.True(proof.Projection.Rational!.IsProved);Assert.True(proof.Projection.Polynomial!.IsProved);
        }
        else Assert.Contains("cross-patch",proof.Projection.Basis.Reason);
        Assert.Equal(before,BrepReferenceSnapshot.Capture(original).CopyBrepBytes());
        ReaderNativeObservation.Record();
    }
}
