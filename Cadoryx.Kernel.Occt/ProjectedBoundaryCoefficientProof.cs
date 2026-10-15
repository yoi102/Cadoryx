namespace Cadoryx.Kernel.Occt.SurfaceProof;

// Mathematical draft only. Original native occurrence/coefficient binding,
// location transforms, trimming, topology and material coverage are separate
// obligations. No caller-supplied "exact" flag can establish those obligations.
internal readonly record struct BoundaryPole3(double X,double Y,double Z,double Weight=1,
    Interval? XBounds=null,Interval? YBounds=null,Interval? ZBounds=null);
internal sealed record BoundaryCurveCoefficients(int Degree,IReadOnlyList<double> ExpandedKnots,
    IReadOnlyList<BoundaryPole3> Poles,bool IsPeriodic=false);
internal readonly record struct BoundaryVector3(double X,double Y,double Z);
internal sealed record BoundaryStoredTransform(int NativeForm,double ScaleFactor,
    IReadOnlyList<double> UnscaledHRowMajor,BoundaryVector3 Translation);
internal sealed record BoundaryProjectionCoefficientCertificate(bool IsProved,string Reason,
    Interval? SquaredErrorUpperBound=null,int CheckedPoleCount=0);

internal static class ProjectedBoundaryCoefficientProof
{
    // Match the stored gp_Pnt::Transform dispatch of pinned OCCT 8.0.1.
    // Multiplying a rounded Value12 matrix would lose the separate H/scale
    // operations and their error enclosure. This is the affine image of the
    // original basis, retaining u, not a copied Line's rescaled parameterization.
    public static BoundaryCurveCoefficients TransformStoredCoefficients(
        BoundaryCurveCoefficients local,BoundaryStoredTransform transform)
    {
        ArgumentNullException.ThrowIfNull(local);ArgumentNullException.ThrowIfNull(transform);
        Validate(local);
        if(transform.NativeForm is <0 or >8||!double.IsFinite(transform.ScaleFactor)||
            transform.UnscaledHRowMajor.Count!=9||transform.UnscaledHRowMajor.Any(v=>!double.IsFinite(v)))
            throw new ArgumentException("Complete finite original stored transform is required.");
        var translation=Components(transform.Translation);
        var poles=new BoundaryPole3[local.Poles.Count];
        for(int index=0;index<poles.Length;index++)
        {
            var p=PoleComponents(local.Poles[index]);
            var world=TransformStoredTuple(p,transform,translation);
            poles[index]=BoundedPole(world,local.Poles[index].Weight);
        }
        return local with{Poles=Array.AsReadOnly(poles)};
    }

    // The same pinned Form dispatch used by the complete coefficient path.
    // A displacement excludes translation; its components are never normalized.
    internal static Interval[] TransformStoredTuple(BoundaryVector3 input,BoundaryStoredTransform transform,bool displacement)
        =>TransformStoredBounds(Components(input),transform,displacement);

    internal static Interval[] TransformStoredBounds(IReadOnlyList<Interval> input,BoundaryStoredTransform transform,bool displacement)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(transform);
        if(input.Count!=3||input.Any(value=>!value.IsValid)||
            transform.NativeForm is <0 or >8||!double.IsFinite(transform.ScaleFactor)||
            transform.UnscaledHRowMajor.Count!=9||transform.UnscaledHRowMajor.Any(v=>!double.IsFinite(v)))
            throw new ArgumentException("Three finite enclosing coordinates and the complete original stored transform are required.");
        var translation=Components(transform.Translation);
        if(displacement)translation=[Interval.Point(0),Interval.Point(0),Interval.Point(0)];
        return TransformStoredTuple(input.ToArray(),transform,translation);
    }

    private static Interval[] TransformStoredTuple(Interval[] p,BoundaryStoredTransform transform,Interval[] translation)
    {
        var world=new Interval[3];
        for(int axis=0;axis<3;axis++)
        {
            Interval value;
            switch(transform.NativeForm)
            {
                case 0: // gp_Identity: no arithmetic.
                    value=p[axis];
                    break;
                case 2: // gp_Translation.
                    value=p[axis]+translation[axis];
                    break;
                case 3: // gp_PntMirror: exact sign reversal, then translation.
                    value=new Interval(-p[axis].High,-p[axis].Low)+translation[axis];
                    break;
                case 6: // gp_Scale: scale first, then translation.
                    value=p[axis]*Interval.Point(transform.ScaleFactor)+translation[axis];
                    break;
                default: // gp_Trsf::Transforms: H first, then scale, then translation.
                    int row=axis*3;
                    value=Interval.Point(transform.UnscaledHRowMajor[row])*p[0]+
                        Interval.Point(transform.UnscaledHRowMajor[row+1])*p[1]+
                        Interval.Point(transform.UnscaledHRowMajor[row+2])*p[2];
                    if(transform.ScaleFactor!=1d)value*=Interval.Point(transform.ScaleFactor);
                    value+=translation[axis];
                    break;
            }
            world[axis]=value;
        }
        return world;
    }

    // Retain the original parameter u of O+uV. This is a coefficient identity,
    // not endpoint sampling used as evidence for a general curve.
    public static BoundaryCurveCoefficients FromAffineLine(BoundaryVector3 origin,BoundaryVector3 tangent,double first,double last)
    {
        if(!double.IsFinite(first)||!double.IsFinite(last)||first>=last||
            tangent.X==0&&tangent.Y==0&&tangent.Z==0)
            throw new ArgumentException("A finite original interval and nonzero affine line tangent are required.");
        var o=Components(origin);var v=Components(tangent);
        BoundaryPole3 At(double parameter)=>BoundedPole(Enumerable.Range(0,3).Select(i=>o[i]+Interval.Point(parameter)*v[i]).ToArray(),1);
        return new(1,[first,first,last,last],[At(first),At(last)]);
    }

    // The matrix must be bound separately to the original retained curve-to-
    // world location. Bounds preserve its floating arithmetic uncertainty;
    // representative coordinates are never substituted for these bounds.
    public static BoundaryCurveCoefficients TransformOriginalCoefficients(BoundaryCurveCoefficients local,IReadOnlyList<double> rowMajor3x4)
    {
        ArgumentNullException.ThrowIfNull(local);ArgumentNullException.ThrowIfNull(rowMajor3x4);
        Validate(local);
        if(rowMajor3x4.Count!=12||rowMajor3x4.Any(v=>!double.IsFinite(v)))
            throw new ArgumentException("A complete finite original affine location matrix is required.");
        var poles=new BoundaryPole3[local.Poles.Count];
        for(int index=0;index<poles.Length;index++)
        {
            var p=PoleComponents(local.Poles[index]);var transformed=new Interval[3];
            for(int axis=0;axis<3;axis++)
            {
                int row=axis*4;
                transformed[axis]=Interval.Point(rowMajor3x4[row])*p[0]+Interval.Point(rowMajor3x4[row+1])*p[1]+
                    Interval.Point(rowMajor3x4[row+2])*p[2]+Interval.Point(rowMajor3x4[row+3]);
            }
            poles[index]=BoundedPole(transformed,local.Poles[index].Weight);
        }
        return local with{Poles=Array.AsReadOnly(poles)};
    }

    // Equal positive rational weights and the complete same basis make every
    // pointwise error a convex combination of the pole errors. Checking every
    // pole therefore bounds the whole original parameter interval, not samples.
    // The original/projected coefficient data must first be bound to the actual
    // native source; this method alone never certifies a CAD feature or face.
    public static BoundaryProjectionCoefficientCertificate Certify(
        BoundaryCurveCoefficients original,BoundaryCurveCoefficients projected,
        BoundaryVector3 planeOrigin,BoundaryVector3 planeNormal,BoundaryVector3 direction,
        double first,double last,double tolerance=1e-7,double minimumAbsNormalDotDirection=1e-6)
    {
        try{return CertifyCore(original,projected,planeOrigin,planeNormal,direction,first,last,tolerance,minimumAbsNormalDotDirection);}
        catch(ArgumentException error){return new(false,error.Message);}
        catch(ArithmeticException error){return new(false,error.Message);}
    }

    private static BoundaryProjectionCoefficientCertificate CertifyCore(
        BoundaryCurveCoefficients original,BoundaryCurveCoefficients projected,
        BoundaryVector3 origin,BoundaryVector3 normal,BoundaryVector3 direction,
        double first,double last,double tolerance,double minimumDot)
    {
        ArgumentNullException.ThrowIfNull(original);ArgumentNullException.ThrowIfNull(projected);
        if(!double.IsFinite(first)||!double.IsFinite(last)||first>=last||
            !double.IsFinite(tolerance)||tolerance<=0||tolerance>1||
            !double.IsFinite(minimumDot)||minimumDot<=0||minimumDot>1)
            return new(false,"Finite original parameters and positive bounded tolerances are required.");
        Validate(original);Validate(projected);
        if(original.Degree!=projected.Degree||original.Poles.Count!=projected.Poles.Count||
            !original.ExpandedKnots.SequenceEqual(projected.ExpandedKnots))
            return new(false,"The complete degree, knot vector or pole count changed; parameter preservation is unproved.");
        if(first<original.ExpandedKnots[original.Degree]||last>original.ExpandedKnots[original.Poles.Count])
            return new(false,"Original finite interval lies outside the proved complete basis support.");
        if(!original.Poles.Select(p=>p.Weight).SequenceEqual(projected.Poles.Select(p=>p.Weight)))
            return new(false,"Actual positive dense weights changed; a rational classification flag cannot replace them.");
        var o=Components(origin);var n=Components(normal);var d=Components(direction);
        Interval denominator=Dot(n,d),normalSquared=Dot(n,n),directionSquared=Dot(d,d);
        if(normalSquared.Low<=0||directionSquared.Low<=0||denominator.Low<=0&&denominator.High>=0)
            return new(false,"The finite projection direction or plane is zero, tangent or unresolved.");
        // This normalized conditioning comparison uses no approximate square
        // root or assumption that the caller's vectors have unit magnitude.
        double absDot=denominator.Low>0?denominator.Low:-denominator.High;
        Interval dotLower=Interval.Point(absDot)*Interval.Point(absDot);
        Interval required=Interval.Point(minimumDot)*Interval.Point(minimumDot)*normalSquared*directionSquared;
        if(dotLower.Low<required.High)
            return new(false,"Non-tangent directional conditioning cannot be certified at the original threshold.");
        Interval budget=Interval.Point(tolerance)*Interval.Point(tolerance);
        var errors=new List<Interval>(original.Poles.Count);
        for(int pole=0;pole<original.Poles.Count;pole++)
        {
            var source=original.Poles[pole];var target=projected.Poles[pole];
            Interval[] p=PoleComponents(source);
            Interval[] q=PoleComponents(target);
            Interval[] displacement=[p[0]-o[0],p[1]-o[1],p[2]-o[2]];
            Interval along=Dot(displacement,n)/denominator;
            Interval squared=Interval.Point(0);
            for(int axis=0;axis<3;axis++)
            {
                Interval error=p[axis]-along*d[axis]-q[axis];
                double magnitude=Math.Max(Math.Abs(error.Low),Math.Abs(error.High));
                squared+=Interval.Point(magnitude)*Interval.Point(magnitude);
            }
            if(squared.High>budget.Low)
                return new(false,"A complete pole's outward-rounded projection error exceeds the unchanged tolerance.",squared,pole+1);
            errors.Add(squared);
        }
        return new(true,"Every coefficient is bounded in the same positive rational basis; whole-interval error is bounded, native binding and material domains remain separate.",Interval.Hull(errors),original.Poles.Count);
    }

    private static void Validate(BoundaryCurveCoefficients curve)
    {
        ArgumentNullException.ThrowIfNull(curve.Poles);ArgumentNullException.ThrowIfNull(curve.ExpandedKnots);
        if(curve.IsPeriodic)throw new ArgumentException("Periodic coefficients require a separate finite chart proof.");
        if(curve.Degree is <1 or >25||curve.Poles.Count<curve.Degree+1||curve.Poles.Count>4096||
            curve.ExpandedKnots.Count!=curve.Poles.Count+curve.Degree+1||curve.ExpandedKnots.Count>8192)
            throw new ArgumentException("Complete finite curve coefficients are missing or exceed the unchanged proof budget.");
        if(curve.Poles.Any(p=>!double.IsFinite(p.X)||!double.IsFinite(p.Y)||!double.IsFinite(p.Z)||!double.IsFinite(p.Weight)||p.Weight<=0))
            throw new ArgumentException("Complete poles and actual dense positive weights must be finite.");
        foreach(var pole in curve.Poles)
        {
            ValidateBounds(pole.X,pole.XBounds);ValidateBounds(pole.Y,pole.YBounds);ValidateBounds(pole.Z,pole.ZBounds);
        }
        for(int index=0;index<curve.ExpandedKnots.Count;index++)
            if(!double.IsFinite(curve.ExpandedKnots[index])||index>0&&curve.ExpandedKnots[index]<curve.ExpandedKnots[index-1])
                throw new ArgumentException("Complete knots must be finite and nondecreasing.");
        if(curve.ExpandedKnots[curve.Degree]>=curve.ExpandedKnots[curve.Poles.Count])
            throw new ArgumentException("The complete finite spline basis is empty.");
        for(int start=0;start<curve.ExpandedKnots.Count;)
        {
            int end=start+1;while(end<curve.ExpandedKnots.Count&&curve.ExpandedKnots[end]==curve.ExpandedKnots[start])end++;
            if(end-start>curve.Degree+1)throw new ArgumentException("Knot multiplicity exceeds the complete basis degree.");
            start=end;
        }
    }
    private static Interval[] Components(BoundaryVector3 value)=>
        [Interval.Point(value.X),Interval.Point(value.Y),Interval.Point(value.Z)];
    private static Interval[] PoleComponents(BoundaryPole3 value)=>
        [value.XBounds??Interval.Point(value.X),value.YBounds??Interval.Point(value.Y),value.ZBounds??Interval.Point(value.Z)];
    private static void ValidateBounds(double representative,Interval? bounds)
    {
        if(bounds is {} b&&(!b.IsValid||representative<b.Low||representative>b.High))
            throw new ArgumentException("Original coefficient bounds are invalid or exclude their representative.");
    }
    private static BoundaryPole3 BoundedPole(IReadOnlyList<Interval> bounds,double weight)
    {
        double Representative(Interval value)=>Math.Clamp(value.Low/2+value.High/2,value.Low,value.High);
        return new(Representative(bounds[0]),Representative(bounds[1]),Representative(bounds[2]),weight,bounds[0],bounds[1],bounds[2]);
    }
    private static Interval Dot(IReadOnlyList<Interval> a,IReadOnlyList<Interval> b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
}
