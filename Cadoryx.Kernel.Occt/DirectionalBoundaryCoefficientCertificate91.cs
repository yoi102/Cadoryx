using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using OcctSharp;
using OcctSharp.CopiedCollections;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.Values;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal static class DirectionalBoundaryCoefficientCertificate91
{
    // Draft for the complete general-surface author path. Do not replace the
    // existing Until path with this restricted Line/Bezier/BSpline dispatcher:
    // its analytic boundaries continue to use their existing exact contract.
    // No caller-supplied exactness flag or scalar native pole error is evidence.
    public static IReadOnlyList<CertifiedBoundaryOccurrence90> CertifyAll(
        Shape originalFace,Axis3 plane,Direction3d direction,CancellationToken cancellationToken=default,Shape? originalGraph=null)
    {
        ArgumentNullException.ThrowIfNull(originalFace);
        cancellationToken.ThrowIfCancellationRequested();
        using var owner=originalGraph is null?DirectionalBoundaryProjections.Project(originalFace,plane,direction):
            DirectionalBoundaryProjections.ProjectInContext(originalGraph,originalFace,plane,direction);
        return CertifyOwnedProjection(owner,plane,direction,cancellationToken);
    }

    // Only the material adapter creates this owner from its original graph and
    // exact member. Use the same native owner for coefficient proof and edges.
    internal static IReadOnlyList<CertifiedBoundaryOccurrence90> CertifyOwnedProjection(
        DirectionalBoundaryProjection owner,Axis3 plane,Direction3d direction,CancellationToken cancellationToken=default)
    {
        ArgumentNullException.ThrowIfNull(owner);cancellationToken.ThrowIfCancellationRequested();
        var certificates=new List<CertifiedBoundaryOccurrence90>(owner.Occurrences.Count);
        // The native owner established complete original TShape/location/
        // orientation multiplicities before copying. Create it here from this
        // exact face, rather than accepting an unrelated caller's owner.
        for(int index=0;index<owner.Occurrences.Count;index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var input=OriginalBoundaryCoefficientReader90.Read(owner,index);
            var projected=ReadProjected(owner,index,out bool projectedRational);
            var source=input.NativeSnapshot.Occurrence;
            var certificate=BoundaryEvaluationBasisProof.Certify(input.WorldCoefficients,
                input.NativeSnapshot.NativeClassifiedRational??false,projected,projectedRational,
                new(plane.Origin.X,plane.Origin.Y,plane.Origin.Z),
                new(plane.Normal.X,plane.Normal.Y,plane.Normal.Z),
                new(direction.X,direction.Y,direction.Z),source.OriginalFirst,source.OriginalLast);
            if(!certificate.IsProved)
                throw new InvalidDataException($"Whole original boundary occurrence {index} projection is unproved: {certificate.Reason}");
            certificates.Add(new(index,source,certificate));
        }
        cancellationToken.ThrowIfCancellationRequested();
        // This detached result certifies coefficient error only. Document,
        // member/revision, material loops, cap domains and feature history must
        // still be established by the author before committing any geometry.
        return certificates.AsReadOnly();
    }

    private static BoundaryCurveCoefficients ReadProjected(DirectionalBoundaryProjection owner,int index,out bool classifiedRational)
    {
        var occurrence=owner.Occurrences[index];
        using var curve=owner.CopyCurve(index);
        using var adaptor=new GeomAdaptorCurve(curve);
        int kind=(int)adaptor.OcctGetType();
        if(kind!=(int)occurrence.ProjectedCurveType)
            throw new InvalidDataException("Actual projected curve dispatch changed from the original occurrence contract.");
        if(kind==6)
        {
            using var spline=adaptor.BSpline()??throw new InvalidDataException("Projected BSpline is absent.");
            classifiedRational=spline.IsRational();
            int degree=spline.Degree(),count=spline.NbPoles(),knotCount=spline.NbKnots();
            if(spline.IsPeriodic()||degree is <1 or >25||count<degree+1||count>4096||knotCount<2||knotCount>8192)
                throw new InvalidDataException("Complete projected finite BSpline basis is unavailable or exceeds its proof budget.");
            var nativePoles=GeomBSplineCurveCollections.Poles(spline);
            if(nativePoles.Lower!=1||nativePoles.Count!=count)
                throw new InvalidDataException("Projected pole collection bounds differ from the actual complete basis.");
            var poles=new BoundaryPole3[count];
            for(int i=0;i<count;i++)
            {
                var p=nativePoles[i+1];
                poles[i]=new(p.X,p.Y,p.Z,spline.Weight(i+1));
            }
            var knots=new List<double>();
            double previous=double.NegativeInfinity;
            for(int i=1;i<=knotCount;i++)
            {
                double knot=spline.Knot(i);int multiplicity=spline.Multiplicity(i);
                if(!double.IsFinite(knot)||knot<=previous||multiplicity<1||multiplicity>degree+1||knots.Count>8192-multiplicity)
                    throw new InvalidDataException("Projected complete knot/multiplicity table is invalid.");
                knots.AddRange(Enumerable.Repeat(knot,multiplicity));previous=knot;
            }
            if(knots.Count!=count+degree+1)
                throw new InvalidDataException("Projected knot vector does not describe the whole original finite basis.");
            return new(degree,knots.AsReadOnly(),Array.AsReadOnly(poles));
        }
        if(kind!=5)throw new InvalidDataException("Projected coefficient family has no proved full-basis dispatcher.");
        using var bezier=adaptor.Bezier()??throw new InvalidDataException("Projected Bezier is absent.");
        classifiedRational=bezier.IsRational();
        int bezierDegree=bezier.Degree(),bezierCount=bezier.NbPoles();
        if(bezierDegree is <1 or >25||bezierCount!=bezierDegree+1)
            throw new InvalidDataException("Projected complete Bezier basis is invalid.");
        var copiedPoles=GeomBezierCurveCollections.Poles(bezier);
        if(copiedPoles.Lower!=1||copiedPoles.Count!=bezierCount)
            throw new InvalidDataException("Projected Bezier pole collection is incomplete.");
        var bezierPoles=new BoundaryPole3[bezierCount];
        for(int i=0;i<bezierCount;i++)
        {
            var p=copiedPoles[i+1];bezierPoles[i]=new(p.X,p.Y,p.Z,bezier.Weight(i+1));
        }
        return new(bezierDegree,[..Enumerable.Repeat(0d,bezierDegree+1),..Enumerable.Repeat(1d,bezierDegree+1)],Array.AsReadOnly(bezierPoles));
    }
}
