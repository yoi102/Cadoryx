namespace Cadoryx.Db.Features;

/// <summary>A body scaled uniformly about <see cref="Center"/> (part coordinates), as the Scale feature of other CAD applications.</summary>
public sealed record ScaleRecipe(GeometryAssetRef Source,double Factor,Vector3d Center) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();
        if(!double.IsFinite(Factor)||Factor<=1e-6||Factor>1e6)throw new CadValidationException("The scale factor must be positive and at most 1,000,000.");
        if(!double.IsFinite(Center.X)||!double.IsFinite(Center.Y)||!double.IsFinite(Center.Z))throw new CadValidationException("The scale centre must be finite.");
    }
}

/// <summary>
/// The part of a body on one side of a plane (the side the plane's normal points to, or the other), as the Split
/// feature of other CAD applications; splitting makes one such feature for each side.
/// </summary>
public sealed record SplitRecipe(GeometryAssetRef Source,RigidTransform3d Plane,bool KeepPositive) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate(){Source.Validate();Plane.Validate();}
}
