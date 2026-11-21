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

/// <summary>
/// Draft on every side face of an extruded body: the faces that are not caps (planar faces parallel to the neutral
/// plane) taper by <see cref="AngleRadians"/> from the neutral plane, as an extrusion's draft option does.
/// </summary>
public sealed record SideDraftRecipe(GeometryAssetRef Source,RigidTransform3d NeutralPlane,double AngleRadians) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();NeutralPlane.Validate();
        if(!double.IsFinite(AngleRadians)||Math.Abs(AngleRadians)<1e-9||Math.Abs(AngleRadians)>=Math.PI/2-1e-6)
            throw new CadValidationException("The draft angle must be between 0° and 90°, not zero.");
    }
}

/// <summary>A thin-walled body: the caps parallel to <see cref="Plane"/> are removed and the walls keep <see cref="Thickness"/> inward.</summary>
public sealed record ThinWallRecipe(GeometryAssetRef Source,RigidTransform3d Plane,double Thickness) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();Plane.Validate();
        if(!double.IsFinite(Thickness)||Thickness<=0||Thickness>1e5)throw new CadValidationException("The wall thickness must be positive.");
    }
}

/// <summary>A surface (sheet) body thickened into a solid by <see cref="Thickness"/> along its normals (negative: the other side).</summary>
public sealed record ThickenRecipe(GeometryAssetRef Source,double Thickness) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();
        if(!double.IsFinite(Thickness)||Math.Abs(Thickness)<1e-6||Math.Abs(Thickness)>1e5)throw new CadValidationException("The thickness must be non-zero.");
    }
}
