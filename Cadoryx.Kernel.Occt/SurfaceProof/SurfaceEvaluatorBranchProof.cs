namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal enum SurfacePatchEvaluation { Rational, ExactUniformPolynomial, RoundedWeightPolynomial, GlobalPolynomial }
internal sealed record SurfacePatchBasis(int USpan,int VSpan,SurfacePatchEvaluation Evaluation);
internal sealed record SurfaceEvaluatorBasisCertificate(bool IsProved,bool UsesPolynomialBasis,
    string Reason,IReadOnlyList<SurfacePatchBasis> Patches,bool RequiresBothBasisProofs=false,int TraceChecks=0);
internal sealed record SurfaceEvaluationProjectionCertificate(bool IsProved,SurfaceEvaluatorBasisCertificate Basis,
    ProjectionCertificate? Rational,ProjectionCertificate? Polynomial);

// Pinned BSplSLib PrepareEvalU/PrepareEvalV inspect the complete active grid,
// comparing abs(weight-reference) to Epsilon(reference). Standard_Real.hxx
// defines Epsilon for positive finite doubles as nextafter(w,+max)-w.
// This inventories mathematical bases; it is not an FP evaluation error bound,
// proof of native identity, finite trim coverage, or a BRep validity certificate.
internal static class SurfaceEvaluatorBranchProof
{
    public static SurfaceEvaluationProjectionCertificate CertifyProjection(TensorProjection raw,bool nativeClassifiedRational)
    {
        var basis=Certify(raw,nativeClassifiedRational);
        if(!basis.IsProved)return new(false,basis,null,null);
        ProjectionCertificate? rational=basis.UsesPolynomialBasis?null:SurfaceProjectionProof.Certify(raw);
        ProjectionCertificate? polynomial=basis.UsesPolynomialBasis||basis.RequiresBothBasisProofs?
            SurfaceProjectionProof.Certify(raw with{Poles=raw.Poles.Select(p=>p with{Weight=1}).ToArray()}):null;
        // Both bounds use exactly the same fixed endpoint conditioning map:
        // the coordinates/intervals are unchanged when only weights change.
        // A segment crosses finitely many spans; equal interface traces make
        // the piecewise function continuous, and each integral has a uniformly
        // positive symmetric Jacobian in that same map. Summing proves global
        // strong monotonicity. Separate certificates without traces cannot do so.
        return new(rational?.IsProved!=false&&polynomial?.IsProved!=false,basis,rational,polynomial);
    }

    public static SurfaceEvaluatorBasisCertificate Certify(TensorProjection raw,bool nativeClassifiedRational)
    {
        try
        {
            Validate(raw);
            var patches=new List<SurfacePatchBasis>();
            for(int u=raw.UDegree;u<raw.UCount;u++)
            for(int v=raw.VDegree;v<raw.VCount;v++)
            {
                if(raw.UKnots[u]==raw.UKnots[u+1]||raw.VKnots[v]==raw.VKnots[v+1])continue;
                var first=raw.Poles[(u-raw.UDegree)*raw.VCount+v-raw.VDegree].Weight;
                // At DBL_MAX, std::nextafter(w,RealLast()) returns w itself.
                double epsilon=first==double.MaxValue?0:Math.BitIncrement(first)-first;
                bool exact=true,rational=false;
                for(int i=u-raw.UDegree;i<=u;i++)
                for(int j=v-raw.VDegree;j<=v;j++)
                {
                    double weight=raw.Poles[i*raw.VCount+j].Weight;
                    exact&=weight==first;
                    rational|=Math.Abs(weight-first)>epsilon;
                }
                patches.Add(new(u,v,!nativeClassifiedRational?SurfacePatchEvaluation.GlobalPolynomial:
                    rational?SurfacePatchEvaluation.Rational:exact?SurfacePatchEvaluation.ExactUniformPolynomial:
                    SurfacePatchEvaluation.RoundedWeightPolynomial));
            }
            if(patches.Count==0)throw new ArgumentException("No nonempty native evaluation patch.");
            bool anyRational=patches.Any(p=>p.Evaluation==SurfacePatchEvaluation.Rational);
            bool roundedShortcut=patches.Any(p=>p.Evaluation==SurfacePatchEvaluation.RoundedWeightPolynomial);
            if(anyRational&&roundedShortcut)
            {
                int checkedTraces=0;
                var byU=patches.GroupBy(p=>p.VSpan).Select(g=>g.OrderBy(p=>p.USpan).ToArray());
                var byV=patches.GroupBy(p=>p.USpan).Select(g=>g.OrderBy(p=>p.VSpan).ToArray());
                foreach(var row in byU.Concat(byV))
                for(int index=1;index<row.Length;index++)
                {
                    var before=row[index-1];var after=row[index];
                    if((before.Evaluation==SurfacePatchEvaluation.Rational)==(after.Evaluation==SurfacePatchEvaluation.Rational))continue;
                    int firstU=Math.Max(before.USpan,after.USpan)-raw.UDegree,lastU=Math.Min(before.USpan,after.USpan);
                    int firstV=Math.Max(before.VSpan,after.VSpan)-raw.VDegree,lastV=Math.Min(before.VSpan,after.VSpan);
                    // The intersection is exactly the nonzero basis trace at a
                    // continuous clamped interior knot, including multiplicity.
                    if(firstU>lastU||firstV>lastV)throw new ArgumentException("Discontinuous patch boundary.");
                    double weight=raw.Poles[firstU*raw.VCount+firstV].Weight;
                    for(int i=firstU;i<=lastU;i++)
                    for(int j=firstV;j<=lastV;j++)
                        if(raw.Poles[i*raw.VCount+j].Weight!=weight)
                            return new(false,false,"Mixed evaluator cross-patch trace equivalence is unproved; separate global certificates are insufficient.",patches,TraceChecks:checkedTraces);
                    checkedTraces++;
                }
                return new(true,false,"Every separating rational/polynomial patch trace has exactly uniform active weights; both projected Jacobian proofs remain required.",patches,true,checkedTraces);
            }
            // Exact equal local weights cancel from the rational basis. Thus
            // those shortcuts may coexist with rational patches without changing
            // the one continuous global rational function. If every patch drops
            // weights, the complete actual evaluator is the global polynomial.
            return new(true,!anyRational,anyRational?
                "Every local shortcut is exactly equivalent to the original rational basis.":
                "Every nonempty native patch uses the same complete polynomial basis.",patches);
        }
        catch(ArgumentException ex){return new(false,false,ex.Message,[]);}
        catch(ArithmeticException ex){return new(false,false,ex.Message,[]);}
    }
    private static void Validate(TensorProjection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if(s.UPeriodic||s.VPeriodic||s.UCount<2||s.VCount<2||(long)s.UCount*s.VCount>4096||s.Poles.Count!=s.UCount*s.VCount)
            throw new ArgumentException("Complete bounded nonperiodic surface grid required.");
        if(s.Poles.Any(p=>!double.IsFinite(p.Weight)||p.Weight<=0))throw new ArgumentException("Every raw weight must remain finite and positive.");
        Knots(s.UKnots,s.UCount,s.UDegree);Knots(s.VKnots,s.VCount,s.VDegree);
    }
    private static void Knots(IReadOnlyList<double> knots,int count,int degree)
    {
        if(degree<1||degree>25||degree>=count||knots.Count!=count+degree+1||
            knots.Any(k=>!double.IsFinite(k))||knots.Zip(knots.Skip(1)).Any(p=>p.First>p.Second))
            throw new ArgumentException("Complete finite expanded knot sequence required.");
        double first=knots[degree],last=knots[count];
        if(first>=last||knots.Take(degree+1).Any(k=>k!=first)||knots.Skip(count).Any(k=>k!=last))
            throw new ArgumentException("Whole clamped basis rectangle required.");
        var interior=knots.Skip(degree+1).Take(count-degree-1).ToArray();
        if(interior.Any(k=>k<=first||k>=last)||interior.GroupBy(k=>k).Any(g=>g.Count()>degree))
            throw new ArgumentException("Interior knot multiplicities must preserve continuity.");
    }
}
