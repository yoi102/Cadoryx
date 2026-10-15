using OcctSharp.DirectionalBoundaryWorkspaces;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

// Uncompiled local90 integration draft. This binds local numeric inputs to the
// actual owner read and encloses the stored local-to-world operation. It is not
// a qualified world-space, material-domain or CAD certificate.
internal sealed record OriginalBoundaryProofInput(
    OriginalLocalCurveCoefficients NativeSnapshot,
    BoundaryCurveCoefficients LocalCoefficients,
    BoundaryCurveCoefficients WorldCoefficients);

internal static class OriginalBoundaryCoefficientReader90
{
    public static OriginalBoundaryProofInput Read(DirectionalBoundaryProjection owner,int index)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if(index<0||index>=owner.Occurrences.Count)throw new ArgumentOutOfRangeException(nameof(index));
        var occurrence=owner.Occurrences[index];
        // The SDK captures these values after original representation guards,
        // before Copy/Transform. Do not derive them from CopyCurve(false).
        var snapshot=owner.GetOriginalLocalCoefficients(index);
        if(!ReferenceEquals(snapshot.Occurrence,occurrence)||snapshot.LocalBasisType!=occurrence.OriginalCurveType)
            throw new InvalidDataException("Original local coefficients are not bound to the requested occurrence.");
        if(!double.IsFinite(occurrence.OriginalFirst)||!double.IsFinite(occurrence.OriginalLast)||
            occurrence.OriginalFirst>=occurrence.OriginalLast||snapshot.IsPeriodic)
            throw new InvalidDataException("A finite nonperiodic original chart is required for this proof input.");
        foreach(var trim in snapshot.TrimChain)
            if(!double.IsFinite(trim.FirstParameter)||!double.IsFinite(trim.LastParameter)||
                trim.FirstParameter>=trim.LastParameter||occurrence.OriginalFirst<trim.FirstParameter||
                occurrence.OriginalLast>trim.LastParameter)
                throw new InvalidDataException("The original edge interval is not covered by every original trim layer.");

        var transform=snapshot.OriginalCombinedTransform;
        if(transform.NativeForm is <0 or >8||!double.IsFinite(transform.ScaleFactor)||
            transform.UnscaledHRowMajor.Count!=9||transform.UnscaledHRowMajor.Any(v=>!double.IsFinite(v))||
            !double.IsFinite(transform.Translation.X)||!double.IsFinite(transform.Translation.Y)||
            !double.IsFinite(transform.Translation.Z)||occurrence.OriginalLocation.Count!=12||
            occurrence.OriginalLocation.Any(v=>!double.IsFinite(v)))
            throw new InvalidDataException("The complete original stored transform is unavailable.");
        // Keep Form/Scale/H/Translation exactly as supplied. Value12 is only an
        // occurrence binding; it is not a reconstruction of the stored state.
        // There is intentionally no unit-scale or raw-local-magnitude gate.
        BoundaryCurveCoefficients coefficients;
        switch((int)snapshot.LocalBasisType)
        {
            case 0: // Actual pinned GeomAbs_Line dispatch, not a fitted spline.
                if(snapshot.LineOrigin is not {} origin||snapshot.LineDirection is not {} direction||
                    snapshot.Degree is not null||snapshot.NativeClassifiedRational is not null||
                    snapshot.Poles.Count!=0||snapshot.ActualDenseWeights.Count!=0||
                    snapshot.Knots.Count!=0||snapshot.Multiplicities.Count!=0)
                    throw new InvalidDataException("Original affine Line values are incomplete.");
                coefficients=ProjectedBoundaryCoefficientProof.FromAffineLine(
                    new(origin.X,origin.Y,origin.Z),new(direction.X,direction.Y,direction.Z),
                    occurrence.OriginalFirst,occurrence.OriginalLast);
                break;
            case 5: // GeomAbs_BezierCurve.
            case 6: // GeomAbs_BSplineCurve.
                if(snapshot.Degree is not {} degree||degree is <1 or >25||
                    snapshot.NativeClassifiedRational is null||snapshot.Poles.Count<degree+1||
                    snapshot.Poles.Count>4096||snapshot.ActualDenseWeights.Count!=snapshot.Poles.Count||
                    snapshot.LineOrigin is not null||snapshot.LineDirection is not null)
                    throw new InvalidDataException("Complete original spline coefficients are required.");
                var poles=new BoundaryPole3[snapshot.Poles.Count];
                for(int i=0;i<poles.Length;i++)
                {
                    var p=snapshot.Poles[i];double weight=snapshot.ActualDenseWeights[i];
                    if(!double.IsFinite(p.X)||!double.IsFinite(p.Y)||!double.IsFinite(p.Z)||
                        !double.IsFinite(weight)||weight<=0)
                        throw new InvalidDataException("Finite poles and every actual positive dense weight are required.");
                    poles[i]=new(p.X,p.Y,p.Z,weight);
                }
                // NativeClassifiedRational remains in NativeSnapshot. Never
                // replace dense weights with ones when that flag is false.
                double[] expanded;
                if((int)snapshot.LocalBasisType==5)
                {
                    if(poles.Length!=degree+1||snapshot.Knots.Count!=0||snapshot.Multiplicities.Count!=0)
                        throw new InvalidDataException("Original Bezier basis metadata is inconsistent.");
                    expanded=[..Enumerable.Repeat(0d,degree+1),..Enumerable.Repeat(1d,degree+1)];
                }
                else
                {
                    if(snapshot.Knots.Count<2||snapshot.Knots.Count!=snapshot.Multiplicities.Count)
                        throw new InvalidDataException("Original spline knots and multiplicities are incomplete.");
                    var values=new List<double>();
                    for(int i=0;i<snapshot.Knots.Count;i++)
                    {
                        double knot=snapshot.Knots[i];int multiplicity=snapshot.Multiplicities[i];
                        if(!double.IsFinite(knot)||i>0&&knot<=snapshot.Knots[i-1]||
                            multiplicity<1||multiplicity>degree+1||values.Count>8192-multiplicity)
                            throw new InvalidDataException("The complete original spline basis exceeds the proof contract.");
                        values.AddRange(Enumerable.Repeat(knot,multiplicity));
                    }
                    expanded=values.ToArray();
                    if(expanded.Length!=poles.Length+degree+1)
                        throw new InvalidDataException("Original nonperiodic knot multiplicities do not cover the full basis.");
                }
                if(occurrence.OriginalFirst<expanded[degree]||occurrence.OriginalLast>expanded[poles.Length])
                    throw new InvalidDataException("The original edge interval lies outside the complete basis support.");
                coefficients=new(degree,Array.AsReadOnly(expanded),Array.AsReadOnly(poles));
                break;
            default:
                throw new InvalidDataException("This local coefficient proof has no certified source basis for that kind.");
        }
        var world=ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(coefficients,
            new(transform.NativeForm,transform.ScaleFactor,transform.UnscaledHRowMajor,
                new(transform.Translation.X,transform.Translation.Y,transform.Translation.Z)));
        // This enclosure preserves the original u. It does not assert that a
        // native CopyCurve/Project result retained u, or prove finite material.
        return new(snapshot,coefficients,world);
    }
}
