using System.Collections.Immutable;
namespace Cadoryx.Db.Features;

/// <summary>A body scaled uniformly about <see cref="Center"/> (part coordinates), as the Scale feature of other CAD applications.</summary>
public sealed record ScaleRecipe(GeometryAssetRef Source,double Factor,Vector3d Center) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();
        if(!double.IsFinite(Factor)||Factor<=1e-6||Factor>1e6)throw CadMessage.Failure("Db.ScaleFactorPositiveMost1","The scale factor must be positive and at most 1,000,000.");
        if(!double.IsFinite(Center.X)||!double.IsFinite(Center.Y)||!double.IsFinite(Center.Z))throw CadMessage.Failure("Db.ScaleCentreFinite","The scale centre must be finite.");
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
/// <summary>From this height above the neutral plane on, the sides lean by this angle.</summary>
public sealed record DraftStep(double Height,double AngleRadians);
/// <summary>
/// Sides leaning by one angle about the neutral plane, or by steps: each step starts again from the undrafted section at its own height (leaving a
/// ledge), or, when continuous, from where the step before ended.
/// </summary>
public sealed record SideDraftRecipe(GeometryAssetRef Source,RigidTransform3d NeutralPlane,double AngleRadians) : GeometryRecipe
{
    public ImmutableArray<DraftStep> Steps {get;init;}=[];
    public bool Continuous {get;init;}
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();NeutralPlane.Validate();
        if(Steps.IsDefault||Steps.Length>64||Continuous&&Steps.IsEmpty)throw CadMessage.Failure("Db.InvalidDraftSteps","Invalid draft steps.");
        double height=0;
        foreach(var step in Steps)
        {
            if(step is null||!double.IsFinite(step.Height)||step.Height-height<=1e-6||!double.IsFinite(step.AngleRadians)||Math.Abs(step.AngleRadians)>=Math.PI/2-1e-6)
                throw CadMessage.Failure("Db.DraftStepsRiseAboveNeutral","Draft steps rise above the neutral plane one after another, with angles below 90°.");
            height=step.Height;
        }
        if(!Steps.IsEmpty&&Math.Abs(AngleRadians)<1e-9&&Steps.All(s=>Math.Abs(s.AngleRadians)<1e-9))throw CadMessage.Failure("Db.NoStepDraftAngle","No step has a draft angle.");
        if(!double.IsFinite(AngleRadians)||Math.Abs(AngleRadians)<1e-9&&Steps.IsEmpty||Math.Abs(AngleRadians)>=Math.PI/2-1e-6)
            throw CadMessage.Failure("Db.DraftAngleBetween090","The draft angle must be between 0° and 90°, not zero.");
    }
}

/// <summary>A thin-walled body: the caps parallel to <see cref="Plane"/> are removed and the walls keep <see cref="Thickness"/> inward.</summary>
public sealed record ThinWallRecipe(GeometryAssetRef Source,RigidTransform3d Plane,double Thickness) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();Plane.Validate();
        if(!double.IsFinite(Thickness)||Thickness<=0||Thickness>1e5)throw CadMessage.Failure("Db.WallThicknessPositive","The wall thickness must be positive.");
    }
}

/// <summary>A surface (sheet) body thickened into a solid by <see cref="Thickness"/> along its normals (negative: the other side).</summary>
public sealed record ThickenRecipe(GeometryAssetRef Source,double Thickness) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();
        if(!double.IsFinite(Thickness)||Math.Abs(Thickness)<1e-6||Math.Abs(Thickness)>1e5)throw CadMessage.Failure("Db.ThicknessNonZero","The thickness must be non-zero.");
    }
}
