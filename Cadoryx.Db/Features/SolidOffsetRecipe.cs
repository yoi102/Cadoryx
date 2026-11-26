namespace Cadoryx.Db.Features;

/// <summary>Signed metric skin/join offset of one whole source solid; no face selection or guessed history.</summary>
public sealed record SolidOffsetRecipe(GeometryAssetRef Source,double Distance):GeometryRecipe
{
    /// <summary>Outside edges meet instead of being rounded.</summary>
    public bool SharpCorners {get;init;}
    /// <summary>Keeps the wall between the source and its offset: a closed hollow body (inwards) or its skin (outwards).</summary>
    public bool Hollow {get;init;}
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();CadGuard.Finite(Distance);
        if(Source.Kind!=BodyKind.Solid||Math.Abs(Distance)<=1e-6||Math.Abs(Distance)>100000)
            throw CadMessage.Failure("Db.SolidOffsetRequiresSolidSigned","Solid offset requires one solid and a signed distance between 0.000001 and 100000 mm in magnitude.");
    }
    public void ValidateApplied(DocumentSnapshot document,FeatureDefinition feature)
    {
        if(feature.Inputs.Length!=1||feature.SketchSource is not null||!document.Features.TryGetValue(feature.Inputs[0],out var source)||source.PartId!=feature.PartId||
            !feature.IsStale&&!feature.IsSuppressed&&(source.IsStale||source.IsSuppressed||source.Result!=Source))
            throw CadMessage.Failure("Db.SolidOffsetSourceForeignStale","Solid offset source is foreign or stale.");
    }
}
