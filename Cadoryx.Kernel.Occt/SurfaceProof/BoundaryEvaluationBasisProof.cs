namespace Cadoryx.Kernel.Occt.SurfaceProof;

// Mathematical bridge to the pinned native evaluator. Callers must obtain
// both classifications from the actual retained source and projected curves.
// Raw coefficients remain intact; these flags do not establish native binding.
internal static class BoundaryEvaluationBasisProof
{
    public static BoundaryProjectionCoefficientCertificate Certify(
        BoundaryCurveCoefficients rawSource,bool sourceRational,
        BoundaryCurveCoefficients rawProjected,bool projectedRational,
        BoundaryVector3 origin,BoundaryVector3 normal,BoundaryVector3 direction,
        double first,double last,double tolerance=1e-7)
    {
        try
        {
            // Validate every raw weight even when the evaluator ignores it.
            _=ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(rawSource,
                new(0,1,[1,0,0,0,1,0,0,0,1],new(0,0,0)));
            _=ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(rawProjected,
                new(0,1,[1,0,0,0,1,0,0,0,1],new(0,0,0)));
            var source=Effective(rawSource,sourceRational);
            var projected=Effective(rawProjected,projectedRational);
            if(source.Poles.Select(p=>p.Weight).SequenceEqual(projected.Poles.Select(p=>p.Weight)))
                return ProjectedBoundaryCoefficientProof.Certify(source,projected,origin,normal,direction,first,last,tolerance);

            // First bound the pole errors using a common source-weight basis.
            var surrogate=projected with{Poles=projected.Poles.Select((p,i)=>p with{Weight=source.Poles[i].Weight}).ToArray()};
            var poleProof=ProjectedBoundaryCoefficientProof.Certify(source,surrogate,origin,normal,direction,first,last,tolerance);
            if(!poleProof.IsProved)return poleProof;
            var ratios=source.Poles.Select((p,i)=>Interval.Point(projected.Poles[i].Weight)/Interval.Point(p.Weight)).ToArray();
            double minimum=ratios.Min(r=>r.Low),maximum=ratios.Max(r=>r.High);
            if(minimum<=0)throw new ArithmeticException("Positive effective weight ratios are unresolved.");
            var relative=(Interval.Point(maximum)-Interval.Point(minimum))/Interval.Point(minimum);
            var anchor=projected.Poles[0];
            Interval diameterSquared=Interval.Point(0);
            foreach(int axis in new[]{0,1,2})
            {
                var a=Coordinate(anchor,axis);
                double bound=projected.Poles.Select(p=>Coordinate(p,axis)-a).Max(v=>Math.Max(Math.Abs(v.Low),Math.Abs(v.High)));
                diameterSquared+=Interval.Point(bound)*Interval.Point(bound);
            }
            // b_i=a_i*r_i/sum(a*r), hence |r_i/sum(a*r)-1|
            // <= (max r-min r)/min r. Subtracting one Q anchor makes
            // this bound translation invariant. (a+b)^2 <= 2a^2+2b^2.
            var squared=Interval.Point(2)*poleProof.SquaredErrorUpperBound!.Value+
                Interval.Point(2)*relative*relative*diameterSquared;
            var budget=Interval.Point(tolerance)*Interval.Point(tolerance);
            return new(squared.High<=budget.Low,
                "Effective evaluator bases bounded using complete positive weight ratios; raw values retained. Native binding and finite material remain separate.",
                squared,source.Poles.Count);
        }
        catch(ArgumentException e){return new(false,e.Message);}
        catch(ArithmeticException e){return new(false,e.Message);}
        catch(IndexOutOfRangeException){return new(false,"Complete evaluator bases differ.");}
    }
    private static BoundaryCurveCoefficients Effective(BoundaryCurveCoefficients raw,bool rational)=>rational?raw:
        raw with{Poles=raw.Poles.Select(p=>p with{Weight=1}).ToArray()};
    private static Interval Coordinate(BoundaryPole3 p,int axis)=>axis switch
    {
        0=>p.XBounds??Interval.Point(p.X),1=>p.YBounds??Interval.Point(p.Y),_=>p.ZBounds??Interval.Point(p.Z)
    };
}
