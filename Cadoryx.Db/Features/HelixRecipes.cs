using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Cadoryx.Db.History;

namespace Cadoryx.Db.Features;

/// <summary>A helix about its axis, or a flat (Archimedean) spiral in the plane square to it.</summary>
public enum HelixKind { Helix, Spiral }
/// <summary>Which two of pitch, turns and height the user gives; the recipe keeps pitch and turns.</summary>
public enum HelixInput { PitchAndRevolutions, HeightAndRevolutions, HeightAndPitch }

/// <summary>
/// A helix or flat spiral as a reference curve (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09): a wire body shown in the view and
/// the tree that a pipe can follow. <see cref="Placement"/> puts the axis on its Z axis, from its origin, with the curve starting on its X
/// axis turned by <see cref="StartAngleRadians"/>. A helix rises by <see cref="Pitch"/> along the axis each turn; a spiral grows by it away
/// from the axis. A helix with a taper lies on a cone whose radius grows by tan(taper) for each unit of height (shrinks when negative).
/// Right-handed turns counter-clockwise seen against the axis' direction as it rises; left-handed the other way. The kernel lays it as a
/// straight line in the parameters of an exact cylinder, cone or plane (surface of revolution of a radial line), so the curve is exact.
/// </summary>
public sealed record HelixRecipe(RigidTransform3d Placement,double Radius,double Pitch,double Revolutions):GeometryRecipe
{
    public HelixKind Kind {get;init;}
    public HelixInput Input {get;init;}
    public double StartAngleRadians {get;init;}
    public double TaperRadians {get;init;}
    public bool LeftHanded {get;init;}
    /// <summary>How far the helix rises along its axis; a spiral stays in its plane.</summary>
    [JsonIgnore] public double Height=>Kind==HelixKind.Spiral?0:Pitch*Revolutions;
    /// <summary>The distance from the axis at the end.</summary>
    [JsonIgnore] public double EndRadius=>Kind==HelixKind.Spiral?Radius+Pitch*Revolutions:Radius+Height*Math.Tan(TaperRadians);
    public override void Validate()
    {
        if(!Enum.IsDefined(Kind)||!Enum.IsDefined(Input))throw CadMessage.Failure("Db.InvalidHelix","Invalid helix definition.");
        Placement.Validate();CadGuard.Positive(Radius,Pitch,Revolutions);CadGuard.Finite(StartAngleRadians,TaperRadians);
        if(Radius>100_000||Pitch>100_000||Revolutions>1000||Math.Abs(StartAngleRadians)>Math.Tau+1e-12||Pitch*Revolutions>1_000_000)
            throw CadMessage.Failure("Db.HelixOutOfRange","The helix radius, pitch or number of turns is out of range.");
        if(Kind==HelixKind.Spiral&&TaperRadians!=0||Math.Abs(TaperRadians)>80*Math.PI/180)
            throw CadMessage.Failure("Db.HelixTaperOutOfRange","The taper of a helix is between -80° and 80°; a flat spiral has none.");
        if(EndRadius<=1e-6)throw CadMessage.Failure("Db.HelixTaperReachesAxis","The taper brings the helix onto its axis before its end: make it smaller or the helix shorter.");
    }
    /// <summary>The point at a turning angle (0 at the start, 2π·turns at the end), in the coordinates of the part.</summary>
    public Vector3d PointAt(double turned)
    {
        double fraction=turned/(Math.Tau*Revolutions);double angle=StartAngleRadians+(LeftHanded?-turned:turned);
        double radius=Kind==HelixKind.Spiral?Radius+Pitch*Revolutions*fraction:Radius+Height*fraction*Math.Tan(TaperRadians);
        return Placement.Apply(new(radius*Math.Cos(angle),radius*Math.Sin(angle),Height*fraction));
    }
}

/// <summary>
/// A spring (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09): a profile swept along a helix or spiral as one solid. The profile is a
/// circle of <see cref="WireDiameter"/> square to the curve at its start, or a closed sketch profile frozen with its plane
/// (<see cref="Profile"/> and <see cref="ProfilePlacement"/>), which the curve must start in. The profile is carried along with the axis kept
/// as its fixed binormal, so it does not twist about the curve.
/// </summary>
public sealed record SpringRecipe(HelixRecipe Helix,double WireDiameter):GeometryRecipe
{
    public SketchProfile? Profile {get;init;}
    public RigidTransform3d ProfilePlacement {get;init;}=RigidTransform3d.Identity;
    public override void Validate()
    {
        Helix.Validate();
        if(Profile is null)
        {
            if(!double.IsFinite(WireDiameter)||WireDiameter is <= 1e-3 or > 10_000)throw CadMessage.Failure("Db.SpringWireOutOfRange","The wire diameter of the spring is out of range.");
            if(WireDiameter>=2*Math.Min(Helix.Radius,Helix.EndRadius))throw CadMessage.Failure("Db.SpringWireReachesAxis","The wire is as thick as the spring is wide: make it thinner or the spring wider.");
            if(Helix.Kind==HelixKind.Helix?WireDiameter>=Helix.Pitch*Math.Cos(Helix.TaperRadians)-1e-9:WireDiameter>=Helix.Pitch-1e-9)
                throw CadMessage.Failure("Db.SpringTurnsTouch","The turns of the spring touch: make the pitch larger than the wire diameter.");
        }
        else
        {
            if(WireDiameter!=0)throw CadMessage.Failure("Db.InvalidSpringProfile","A spring has a wire diameter or a profile, not both.");
            Profile.Validate();ProfilePlacement.Validate();
            if(Profile.Holes.Length+Profile.PolygonHoles.Length+Profile.MixedHoles.Length+Profile.Islands.Length>0)
                throw CadMessage.Failure("Db.SpringProfileOneLoop","A spring's profile is one closed loop without holes.");
        }
    }
}

/// <summary>
/// A constant-radius fillet between two sets of faces of one body (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09). OCCT rounds
/// exactly only along edges two faces share, so the fillet rounds every edge between a face of the first set and one of the second; sets
/// that share no edge are refused (the blend of faces apart is only approximated by OCCT).
/// </summary>
public sealed record FaceFilletRecipe(GeometryAssetRef Source,ImmutableArray<ExactTopologySelection> FirstFaces,ImmutableArray<ExactTopologySelection> SecondFaces,double Radius):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();
        if(Source.Kind!=BodyKind.Solid)throw CadMessage.Failure("Db.FaceFilletNeedsSolid","A face fillet rounds faces of one solid.");
        FaceBlendSelections.Validate(Source,FirstFaces,SecondFaces);
        if(!double.IsFinite(Radius)||Radius is <= 1e-6 or > 100_000)throw CadMessage.Failure("Db.FaceFilletRadiusOutOfRange","The fillet radius is out of range.");
    }
}

/// <summary>
/// A full round fillet (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09): the centre face is replaced by a round tangent to both side
/// faces and to the centre face's plane, its radius given by the geometry. Made only where that is proved exact: two parallel flat sides
/// facing away from each other and a flat rectangular centre face square to them between them, so the round is a half cylinder of half
/// the width; anything else is refused.
/// </summary>
public sealed record FullRoundFilletRecipe(GeometryAssetRef Source,ImmutableArray<ExactTopologySelection> FirstSide,ImmutableArray<ExactTopologySelection> Centre,ImmutableArray<ExactTopologySelection> SecondSide):GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();
        if(Source.Kind!=BodyKind.Solid)throw CadMessage.Failure("Db.FaceFilletNeedsSolid","A face fillet rounds faces of one solid.");
        FaceBlendSelections.Validate(Source,FirstSide,Centre,SecondSide);
    }
}

/// <summary>The face sets of a face fillet or full round: faces of the source's exact topology, none in two sets.</summary>
public static class FaceBlendSelections
{
    public static void Validate(GeometryAssetRef source,params ImmutableArray<ExactTopologySelection>[] sets)
    {
        if(sets.Any(s=>s.IsDefaultOrEmpty||s.Length>256||s.Any(f=>f is null)))throw CadMessage.Failure("Db.FaceBlendSetsNeedFaces","Each set of faces of the fillet needs at least one face.");
        var all=sets.SelectMany(s=>s).ToArray();
        foreach(var face in all)
        {
            face.Validate();
            if(face.Kind!=HistoryShapeKind.Face||face.Asset!=source.AssetId||face.Revision!=source.Revision||!ContourLocalProgram.SameSource(face,all[0]))
                throw CadMessage.Failure("Db.FaceBlendFacesOfSource","The faces of the fillet must be faces of its one body as it is now.");
        }
        if(all.Select(f=>f.FullTopologyIndex).Distinct().Count()!=all.Length)throw CadMessage.Failure("Db.FaceBlendFaceInTwoSets","A face is in two sets of the fillet: each face goes in one set.");
    }
    public static ImmutableArray<ExactTopologySelection> Faces(GeometryRecipe recipe)=>recipe switch
    {
        FaceFilletRecipe f=>[..f.FirstFaces,..f.SecondFaces],
        FullRoundFilletRecipe r=>[..r.FirstSide,..r.Centre,..r.SecondSide],
        _=>[]
    };
    public static bool HasCurrentSource(GeometryRecipe recipe,DocumentSnapshot document)
    {
        var faces=Faces(recipe);var source=recipe switch{FaceFilletRecipe f=>f.Source,FullRoundFilletRecipe r=>r.Source,_=>null};
        return !faces.IsDefaultOrEmpty&&source is not null&&document.Id==faces[0].DocumentId&&document.Features.TryGetValue(faces[0].FeatureId,out var feature)&&
            !feature.IsStale&&!feature.IsSuppressed&&feature.Result==source;
    }
}
