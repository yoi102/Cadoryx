using System.Collections.Immutable;
using Cadoryx.Db.History;

namespace Cadoryx.Db.Features;

public enum FaceDraftPropagation { SelectedFaceOnly=0, TangentChain=1 }
/// <summary>A wall of its own thickness behind one face.</summary>
public sealed record ShellFaceThickness(ExactTopologySelection Face,double Thickness);
public sealed record ShellRecipe(GeometryAssetRef Source,ImmutableArray<ExactTopologySelection> ClosingFaces,
    double Thickness,bool Outward=false):GeometryRecipe
{
    public ImmutableArray<ShellFaceThickness> FaceThicknesses {get;init;}=[];
    /// <summary>Outside edges of an outward shell meet instead of being rounded.</summary>
    public bool SharpCorners {get;init;}
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        if(ClosingFaces.IsDefaultOrEmpty||FaceThicknesses.IsDefault||FaceThicknesses.Any(t=>t is null))throw CadMessage.Failure("Db.SelectDistinctFacesSolidSource","Select distinct faces of one solid source.");
        FaceFeatureRecipes.ValidateSelections(Source,ClosingFaces.Concat(FaceThicknesses.Select(t=>t.Face)));CadGuard.Positive(Thickness);
        foreach(var t in FaceThicknesses)if(!double.IsFinite(t.Thickness)||t.Thickness<=1e-6||t.Thickness>100000)throw CadMessage.Failure("Db.InvalidShellWallThickness","Invalid shell wall thickness.");
        if(Thickness<=1e-6||Thickness>100000)throw CadMessage.Failure("Db.InvalidShellWallThickness","Invalid shell wall thickness.");
    }
}
public sealed record DraftFaceProgram(Guid Id,ExactTopologySelection Face,double Angle,RigidTransform3d NeutralPlane,
    Vector3d PullDirection,FaceDraftPropagation Propagation=FaceDraftPropagation.SelectedFaceOnly,Guid? Datum=null,Guid? DatumRevision=null)
{
    public string AngleProperty=>"Angle:"+Id.ToString("N");
    public void Validate()
    {
        if(Id==Guid.Empty||!Enum.IsDefined(Propagation)||(Datum is null)!=(DatumRevision is null)||Datum==Guid.Empty||DatumRevision==Guid.Empty)
            throw CadMessage.Failure("Db.InvalidDraftFaceProgramIdentity","Invalid draft face program identity or propagation.");
        if(Face is null)throw CadMessage.Failure("Db.DraftProgramNeedsExplicitFace","A draft program needs an explicit face.");
        Face.Validate();NeutralPlane.Validate();CadGuard.Finite(Angle,PullDirection.X,PullDirection.Y,PullDirection.Z);
        if(Math.Abs(Angle)<=1e-4||Math.Abs(Angle)>=Math.PI/2||PullDirection.Length<1e-8||PullDirection.Length>1000000)
            throw CadMessage.Failure("Db.DraftAngleExceedKernelNo","Draft angle must exceed the kernel no-op threshold and remain below 90 degrees; choose a nonzero pull direction.");
    }
}
public sealed record DraftRecipe(GeometryAssetRef Source,ImmutableArray<DraftFaceProgram> Programs):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        if(Programs.IsDefaultOrEmpty||Programs.Length>256||Programs.Any(p=>p is null)||Programs.Select(p=>p.Id).Distinct().Count()!=Programs.Length)
            throw CadMessage.Failure("Db.DraftNeedsDistinctBoundedFace","A draft needs distinct bounded face programs.");
        foreach(var program in Programs)program.Validate();FaceFeatureRecipes.ValidateSelections(Source,Programs.Select(p=>p.Face));
    }
    public DraftRecipe Refresh(DocumentSnapshot doc,DefinitionId owner)=>this with{Programs=Programs.Select(p=>
    {
        if(p.Datum is not {} id)return p;
        if(!doc.Datums.Planes.TryGetValue(id,out var plane)||plane.PartId!=owner)
            throw CadMessage.Failure("Db.DraftNeutralDatumMissingBelongs","Draft neutral datum is missing or belongs to another part.");
        if(plane.IsStale)throw new DatumSourceUnavailableException();
        return p with{NeutralPlane=plane.Frame,DatumRevision=plane.Revision};
    }).ToImmutableArray()};
}
public static class FaceFeatureRecipes
{
    public static IEnumerable<ExactTopologySelection> Faces(GeometryRecipe recipe)=>recipe switch
    {ShellRecipe r=>r.ClosingFaces.Concat(r.FaceThicknesses.Select(t=>t.Face)),DraftRecipe r=>r.Programs.Select(p=>p.Face),PlanarPushPullRecipe r=>[r.Face],DefeatureRecipe r=>r.Faces,FaceOffsetRecipe r=>r.Faces,FaceFilletRecipe or FullRoundFilletRecipe=>FaceBlendSelections.Faces(recipe),_=>[]};
    public static GeometryAssetRef Source(GeometryRecipe recipe)=>recipe switch
    {ShellRecipe r=>r.Source,DraftRecipe r=>r.Source,PlanarPushPullRecipe r=>r.Source,DefeatureRecipe r=>r.Source,FaceOffsetRecipe r=>r.Source,FaceFilletRecipe r=>r.Source,FullRoundFilletRecipe r=>r.Source,_=>throw CadMessage.Failure("Db.NotFaceFeature","Not a face feature.")};
    internal static void ValidateSelections(GeometryAssetRef source,IEnumerable<ExactTopologySelection> selections)
    {
        source.Validate();var faces=selections.ToArray();
        if(source.Kind!=BodyKind.Solid||faces.Length is <1 or >256||faces.Any(f=>f is null)||faces.Select(f=>f.FullTopologyIndex).Distinct().Count()!=faces.Length)
            throw CadMessage.Failure("Db.SelectDistinctFacesSolidSource","Select distinct faces of one solid source.");
        var first=faces[0];foreach(var face in faces)
        {
            face.Validate();
            if(face.Kind!=HistoryShapeKind.Face||face.DocumentId!=first.DocumentId||face.FeatureId!=first.FeatureId||face.Fingerprint!=first.Fingerprint||
                face.AdapterVersion!=first.AdapterVersion||face.Asset!=source.AssetId||face.Revision!=source.Revision)
                throw CadMessage.Failure("Db.SelectedFacesNotShareExact","Selected faces do not share the exact source identity, revision and fingerprint.");
        }
    }
    public static bool HasCurrentSource(DocumentSnapshot doc,GeometryRecipe recipe)
    {
        var face=Faces(recipe).First();return face.DocumentId==doc.Id&&doc.Features.TryGetValue(face.FeatureId,out var target)&&
            !target.IsStale&&!target.IsSuppressed&&target.Result==Source(recipe);
    }
    public static void ValidateApplied(DocumentSnapshot doc,FeatureDefinition feature)
    {
        if(feature.Recipe is not (ShellRecipe or DraftRecipe or PlanarPushPullRecipe or DefeatureRecipe or FaceOffsetRecipe or FaceFilletRecipe or FullRoundFilletRecipe))return;var faces=Faces(feature.Recipe).ToArray();var first=faces[0];
        // A frozen feature keeps the faces it was picked on, also when its input is now another feature of the part (2026-12-14).
        if(first.DocumentId!=doc.Id||feature.Inputs.Length!=1||!feature.IsStale&&feature.Inputs[0]!=first.FeatureId||
            !doc.Features.TryGetValue(first.FeatureId,out var target)||target.PartId!=feature.PartId||feature.SketchSource is not null||
            !feature.IsStale&&!HasCurrentSource(doc,feature.Recipe))throw CadMessage.Failure("Db.FaceFeatureSourceForeignStale","Face feature source is foreign or stale.");
        if(feature.Recipe is DraftRecipe draft)
        {
            var refreshed=feature.IsStale?draft:draft.Refresh(doc,feature.PartId);
            if(!feature.IsStale&&draft.Programs.Zip(refreshed.Programs).Any(p=>p.First.DatumRevision!=p.Second.DatumRevision||!DatumPlanes.SameFrame(p.First.NeutralPlane,p.Second.NeutralPlane)))
                throw CadMessage.Failure("Db.DraftNeutralPlaneDatumCache","Draft neutral plane datum cache is stale.");
        }
    }
}
