using System.Collections.Immutable;
using Cadoryx.Db.History;

namespace Cadoryx.Db.Features;

/// <summary>Extrudes the actual finite planar face domain along its proved outward normal.</summary>
public sealed record PlanarPushPullRecipe(GeometryAssetRef Source,ExactTopologySelection Face,double Distance,Vector3d OutwardNormal):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        FaceFeatureRecipes.ValidateSelections(Source,[Face]);CadGuard.Finite(Distance,OutwardNormal.X,OutwardNormal.Y,OutwardNormal.Z);
        if(Math.Abs(Distance)<=1e-6||Math.Abs(Distance)>100000||Math.Abs(OutwardNormal.Length-1)>1e-9)
            throw CadMessage.Failure("Db.PlanarFacePushPullRequires","Planar face push/pull requires a signed distance above 0.000001 mm and a unit native outward normal.");
    }
}
/// <summary>Heals explicitly selected source faces with native defeaturing; never simply opens a shell.</summary>
public sealed record DefeatureRecipe(GeometryAssetRef Source,ImmutableArray<ExactTopologySelection> Faces):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        if(Faces.IsDefault)throw CadMessage.Failure("Db.InitializeFaceRemovalCollection","Initialize the face removal collection.");
        FaceFeatureRecipes.ValidateSelections(Source,Faces);
    }
}
public enum FaceMoveKind { Translate=0, Rotate=1, Radius=2, ControlPoint=3 }
/// <summary>A rigid move of picked faces, a new radius for round ones, or an inner control point of a freeform one moved by the vector. Coordinates are those of the body.</summary>
public sealed record FaceMove(FaceMoveKind Kind,Vector3d Vector,Vector3d Origin,Vector3d Direction,double Angle,double Radius,int Pole=-1)
{
    public static FaceMove ControlPoint(int pole,Vector3d vector)=>new(FaceMoveKind.ControlPoint,vector,Vector3d.Zero,Vector3d.UnitZ,0,0,pole);
    public static FaceMove Translate(Vector3d vector)=>new(FaceMoveKind.Translate,vector,Vector3d.Zero,Vector3d.UnitZ,0,0);
    public static FaceMove Rotate(Vector3d origin,Vector3d direction,double angle)=>new(FaceMoveKind.Rotate,Vector3d.Zero,origin,direction,angle,0);
    public static FaceMove NewRadius(double radius)=>new(FaceMoveKind.Radius,Vector3d.Zero,Vector3d.Zero,Vector3d.UnitZ,0,radius);
    public void Validate()
    {
        CadGuard.Finite(Vector.X,Vector.Y,Vector.Z,Origin.X,Origin.Y,Origin.Z,Direction.X,Direction.Y,Direction.Z,Angle,Radius);
        if(!Enum.IsDefined(Kind)||Math.Abs(Direction.Length-1)>1e-9||Kind is FaceMoveKind.Translate or FaceMoveKind.ControlPoint&&Vector.Length is <=1e-6 or >100000||
            Kind==FaceMoveKind.Rotate&&(Math.Abs(Angle)<=1e-9||Math.Abs(Angle)>Math.PI)||Kind==FaceMoveKind.Radius&&Radius is <=1e-6 or >100000)
            throw CadMessage.Failure("Db.FaceMoveNeedsDistanceAngle","A face move needs a distance, an angle up to 180 degrees about a unit axis, or a positive radius.");
        if(Kind is not (FaceMoveKind.Translate or FaceMoveKind.ControlPoint)&&Vector!=Vector3d.Zero||Kind!=FaceMoveKind.Rotate&&(Angle!=0||Origin!=Vector3d.Zero||Direction!=Vector3d.UnitZ)||Kind!=FaceMoveKind.Radius&&Radius!=0||(Kind==FaceMoveKind.ControlPoint?Pole is <0 or >=1_000_000:Pole!=-1))
            throw CadMessage.Failure("Db.FaceMoveCarriesValuesOwn","A face move carries only the values of its own kind.");
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public RigidTransform3d Transform
    {
        get
        {
            if(Kind==FaceMoveKind.Translate)return RigidTransform3d.Translate(Vector.X,Vector.Y,Vector.Z);
            var rotation=Quaterniond.FromAxisAngle(Direction,Angle);return new(Origin-rotation.Rotate(Origin),rotation);
        }
    }
}
/// <summary>
/// Moves the selected faces of a solid along their own normals by <see cref="Distance"/> (positive adds material), for any surface type:
/// planes, cylinders, cones, spheres, tori and B-splines. Neighbouring faces are extended or trimmed to meet the moved faces.
/// </summary>
public sealed record FaceOffsetRecipe(GeometryAssetRef Source,ImmutableArray<ExactTopologySelection> Faces,double Distance):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    /// <summary>A rigid move or new radius instead of the distance, which is then zero.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public FaceMove? Move {get;init;}
    public override void Validate()
    {
        if(Faces.IsDefault)throw CadMessage.Failure("Db.InitializeFaceOffsetCollection","Initialize the face offset collection.");
        FaceFeatureRecipes.ValidateSelections(Source,Faces);CadGuard.Finite(Distance);
        if(Move is {} move){move.Validate();if(Distance!=0)throw CadMessage.Failure("Db.FaceMoveNoOffsetDistance","A face move has no offset distance.");return;}
        if(Math.Abs(Distance)<=1e-6||Math.Abs(Distance)>100000)throw CadMessage.Failure("Db.FaceOffsetRequiresSignedDistance","Face offset requires a signed distance above 0.000001 mm.");
    }
}
