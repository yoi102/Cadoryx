using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Security.Cryptography;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal sealed record NativeSurfaceEvaluatorCertificate91(string OriginalBrepSha256,
    bool NativeClassifiedRational,IReadOnlyList<double> OriginalWeights,SurfaceEvaluationProjectionCertificate Projection);

internal static class NativeSurfaceEvaluatorProof91
{
    public static NativeSurfaceEvaluatorCertificate91 Certify(Shape original,ModelPoint direction,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(original);token.ThrowIfCancellationRequested();
        if(original.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)throw new ArgumentException("One original finite face required.");
        byte[] before=BrepReferenceSnapshot.Capture(original).CopyBrepBytes();
        var representation=FreeformAuthoring.InspectOriginalSurfaceRepresentation(original);
        if(representation.HasAlternateEvaluator)throw new InvalidDataException("Original alternate surface evaluator has no coefficient proof.");
        _=FreeformAuthoring.InspectOriginalFacePCurveRepresentations(original);
        var snapshot=FreeformAuthoring.GetSurfaceCoefficientSnapshot(original);var definition=snapshot.Definition;
        var kind=representation.OriginalKind switch
        {
            global::OCCT.GeomAbs_SurfaceType.GeomAbs_BezierSurface=>FreeformGeometryKind.Bezier,
            global::OCCT.GeomAbs_SurfaceType.GeomAbs_BSplineSurface=>FreeformGeometryKind.BSpline,
            _=>throw new InvalidDataException("Original surface family has no evaluator branch certificate.")
        };
        double[] weights=snapshot.NativeWeights.ToArray();
        if(definition.Kind!=kind||weights.Length!=checked(definition.UPoleCount*definition.VPoleCount)||
            weights.Any(w=>!double.IsFinite(w)||w<=0)||
            (definition.Weights.Count==0?weights.Any(w=>w!=1):!definition.Weights.SequenceEqual(weights)))
            throw new InvalidDataException("Original dense native weights do not match the retained coefficient definition.");
        using var unit=new global::OCCT.gp_Dir(direction.X,direction.Y,direction.Z);var xyz=(X: unit.X(), Y: unit.Y(), Z: unit.Z());
        var raw=SurfaceDataReader.FromDefinition(definition,new(xyz.X,xyz.Y,xyz.Z));
        var domain=original.GetFaceSurfaceSnapshot();
        if(!double.IsFinite(domain.FirstUParameter)||!double.IsFinite(domain.LastUParameter)||
            !double.IsFinite(domain.FirstVParameter)||!double.IsFinite(domain.LastVParameter)||
            domain.FirstUParameter>=domain.LastUParameter||domain.FirstVParameter>=domain.LastVParameter||
            domain.FirstUParameter<raw.UKnots[raw.UDegree]||domain.LastUParameter>raw.UKnots[raw.UCount]||
            domain.FirstVParameter<raw.VKnots[raw.VDegree]||domain.LastVParameter>raw.VKnots[raw.VCount])
            throw new InvalidDataException("Original finite face leaves the complete certified basis rectangle; extrapolated basis values are not a partition-of-unity proof.");
        var proof=SurfaceEvaluatorBranchProof.CertifyProjection(raw,snapshot.NativeClassifiedRational);
        if(!before.SequenceEqual(BrepReferenceSnapshot.Capture(original).CopyBrepBytes()))
            throw new InvalidDataException("Evaluator certification changed the original surface.");
        token.ThrowIfCancellationRequested();
        return new(Convert.ToHexString(SHA256.HashData(before)),snapshot.NativeClassifiedRational,Array.AsReadOnly(weights),proof);
    }
}
