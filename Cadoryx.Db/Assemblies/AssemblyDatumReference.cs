namespace Cadoryx.Db.Assemblies;

/// <summary>A sphere datum is its centre (the axis only orients it); a cone datum is its apex, its axis pointing into the opening and
/// its half-angle; a torus datum is its centre, its axis, its major radius (centre to tube centre) and its minor (tube) radius.</summary>
public enum AssemblyDatumGeometry { PlaneFace, CylinderFace, CircleEdge, SphereFace, ConeFace, TorusFace }

/// <summary>One analytic datum on an exact, immutable body BRep. The full-map index is meaningful
/// only together with the asset, revision, fingerprint and owning occurrence path.</summary>
public sealed record AssemblyDatumReference(OccurrencePath Path,DefinitionId DefinitionId,BodyId BodyId,
    FeatureId? FeatureId,GeometryRevisionId Revision,AssetId Asset,string Fingerprint,
    int FullTopologyIndex,AssemblyDatumGeometry Geometry,Vector3d LocalPoint,
    Vector3d LocalAxis,double RadiusMm,int SchemaVersion=1,double HalfAngleRad=0,double MinorRadiusMm=0)
{
    public void Validate(DocumentId document)
    {
        if(Path is null||Path.DocumentId!=document||Path.Slots.IsEmpty||Path.Slots.Length>128||
           SchemaVersion!=1||!Enum.IsDefined(Geometry)||FullTopologyIndex is <0 or >100000||
           Fingerprint is not {Length:64}||!Fingerprint.All(Uri.IsHexDigit)||
           !double.IsFinite(RadiusMm)||RadiusMm<0||
           Geometry!=AssemblyDatumGeometry.PlaneFace&&RadiusMm<=0||
           !double.IsFinite(HalfAngleRad)||(Geometry==AssemblyDatumGeometry.ConeFace?HalfAngleRad is <=1e-6 or >=Math.PI/2-1e-6:HalfAngleRad!=0)||
           !double.IsFinite(MinorRadiusMm)||(Geometry==AssemblyDatumGeometry.TorusFace?MinorRadiusMm is <=1e-6 or >1e9:MinorRadiusMm!=0))
            throw CadMessage.Failure("Db.InvalidAssemblyDatumEvidence","Invalid assembly datum evidence.");
        CadGuard.Id(DefinitionId);CadGuard.Id(BodyId);CadGuard.Id(Revision);Asset.Validate();
        if(FeatureId is {} feature)CadGuard.Id(feature);
        LocalPoint.Validate();LocalAxis.Validate();
        if(Math.Abs(LocalAxis.Length-1)>1e-8)
            throw CadMessage.Failure("Db.AssemblyDatumDirectionUnitLength","Assembly datum direction must be unit length.");
    }
    public bool IsCurrent(DocumentSnapshot document,OccurrencePath path,DefinitionId definition)
    {
        if(!Path.Equals(path)||DefinitionId!=definition||
           document.Definitions.GetValueOrDefault(definition) is not PartDefinition part||
           !part.Bodies.Contains(BodyId)||!document.Bodies.TryGetValue(BodyId,out var body)||
           body.Geometry.Revision!=Revision||body.Geometry.AssetId!=Asset)return false;
        return FeatureId is not {} id||document.Features.TryGetValue(id,out var feature)&&
            feature.PartId==definition&&feature.OutputBodyId==BodyId&&!feature.IsStale&&
            feature.Result.Revision==Revision&&feature.Result.AssetId==Asset;
    }
}
