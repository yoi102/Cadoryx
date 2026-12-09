using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// The data of step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (part basics, 2026-12-09) in a recipe: a revolution's direction, second angle and
/// "up to" end, a helix or spiral, a spring, a face fillet and a full round. A file that carries any of them declares
/// <see cref="PartBasicsCapability.Name"/> and is written as <see cref="ExtendedModelingCapability.PartBasicsVersion"/>, so an older reader
/// refuses it instead of dropping what it does not know.
/// </summary>
[MessagePackObject]
public sealed record PackPartBasics([property:Key(0)] PackRevolveEnds? Revolve=null,[property:Key(1)] PackHelix? Helix=null,
    [property:Key(2)] PackSpring? Spring=null,[property:Key(3)] PackFaceBlend? Blend=null);
[MessagePackObject]
public sealed record PackRevolveEnds([property:Key(0)] int Side,[property:Key(1)] double SecondAngle,[property:Key(2)] int? LimitKind=null,
    [property:Key(3)] double[]? LimitPoint=null,[property:Key(4)] double[]? LimitNormal=null);
[MessagePackObject]
public sealed record PackHelix([property:Key(0)] int Kind,[property:Key(1)] int Input,[property:Key(2)] bool LeftHanded,[property:Key(3)] double[] Values,[property:Key(4)] PackTransform Placement);
[MessagePackObject]
public sealed record PackSpring([property:Key(0)] double WireDiameter,[property:Key(1)] PackRecipe? Profile=null);
[MessagePackObject]
public sealed record PackFaceBlend([property:Key(0)] PackExactTopologySelection[][] Sets);

/// <summary>Reader capability for the data of step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (part basics).</summary>
public static class PartBasicsCapability
{
    public const string Name="cadoryx.part-basics.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>Uses(f.Recipe));
    public static bool Uses(GeometryRecipe recipe)=>recipe is HelixRecipe or SpringRecipe or FaceFilletRecipe or FullRoundFilletRecipe||
        recipe is RevolveRecipe revolution&&!RevolveEnds.IsPlain(revolution)||recipe is ExtrusionPatternRecipe pattern&&Uses(pattern.Template);
}

internal static partial class MessagePackSections
{
    private static bool IsPartBasicsKind(string kind)=>kind is "helix" or "spring" or "face-fillet" or "full-round-fillet";
    private static bool IsRevolutionKind(string kind)=>kind is "revolve" or "revolve-circle" or "revolve-arc" or "revolve-mixed" or "revolve-bezier" or "revolve-spline";
    /// <summary>The part basics payload is carried only by the kinds that have it, and only the parts each kind has.</summary>
    private static bool PartBasicsFits(PackRecipe r)=>r.PartBasics is {} p&&(IsRevolutionKind(r.Kind)?p is {Revolve:not null,Helix:null,Spring:null,Blend:null}:
        r.Kind switch
        {
            "helix"=>p is {Revolve:null,Helix:not null,Spring:null,Blend:null},
            "spring"=>p is {Revolve:null,Helix:not null,Spring:not null,Blend:null},
            "face-fillet" or "full-round-fillet"=>p is {Revolve:null,Helix:null,Spring:null,Blend:not null},
            _=>false
        });

    private static PackPartBasics? PackRevolveEnds(RevolveRecipe recipe)=>RevolveEnds.IsPlain(recipe)?null:new(Revolve:new((int)recipe.Side,recipe.SecondAngleRadians,
        recipe.Limit is {} limit?(int)limit.Kind:null,recipe.Limit is {} at?[at.Point.X,at.Point.Y,at.Point.Z]:null,recipe.Limit is {} plane?[plane.Normal.X,plane.Normal.Y,plane.Normal.Z]:null));
    private static RevolveRecipe WithRevolveEnds(PackRecipe r,RevolveRecipe revolution)
    {
        if(r.PartBasics?.Revolve is not {} ends)return revolution;
        if(ends.Side is <0 or >3||(ends.LimitKind is null)!=(ends.LimitPoint is null)||(ends.LimitKind is null)!=(ends.LimitNormal is null)||
            ends.LimitKind is not (null or 0 or 1)||ends.LimitPoint is not (null or {Length:3})||ends.LimitNormal is not (null or {Length:3}))
            throw new CadMessage("IO.InvalidRevolutionEnds","Invalid revolution ends.").Corrupt();
        var result=revolution with{Side=(ExtrusionSide)ends.Side,SecondAngleRadians=ends.SecondAngle,
            Limit=ends.LimitKind is {} kind?new((RevolveLimitKind)kind,new(ends.LimitPoint![0],ends.LimitPoint[1],ends.LimitPoint[2]),new(ends.LimitNormal![0],ends.LimitNormal[1],ends.LimitNormal[2])):null};
        // Written only when the revolution is not a plain one: a plain revolution with the payload is not one this writer makes.
        if(RevolveEnds.IsPlain(result))throw new CadMessage("IO.InvalidRevolutionEnds","Invalid revolution ends.").Corrupt();
        return result;
    }

    private static PackHelix PackHelixValues(HelixRecipe h)=>new((int)h.Kind,(int)h.Input,h.LeftHanded,[h.Radius,h.Pitch,h.Revolutions,h.StartAngleRadians,h.TaperRadians],T(h.Placement));
    private static HelixRecipe ReadHelixValues(PackHelix h)
    {
        if(h.Values is not {Length:5}||h.Placement is null||h.Kind is not (0 or 1)||h.Input is not (0 or 1 or 2))throw new CadMessage("IO.InvalidHelix","Invalid helix.").Corrupt();
        var v=h.Values;
        var helix=new HelixRecipe(T(h.Placement),v[0],v[1],v[2]){Kind=(HelixKind)h.Kind,Input=(HelixInput)h.Input,LeftHanded=h.LeftHanded,StartAngleRadians=v[3],TaperRadians=v[4]};
        helix.Validate();return helix;
    }

    private static PackRecipe PackPartBasicsRecipe(GeometryRecipe recipe)
    {
        recipe.Validate();
        return recipe switch
        {
            HelixRecipe helix=>new("helix",[],null,[],[],0,PartBasics:new(Helix:PackHelixValues(helix))),
            SpringRecipe spring=>new("spring",[],null,[],[],0,PartBasics:new(Helix:PackHelixValues(spring.Helix),
                Spring:new(spring.WireDiameter,spring.Profile is {} profile?R(new ExtrudeRecipe(profile,1,spring.ProfilePlacement)):null))),
            FaceFilletRecipe fillet=>new("face-fillet",[fillet.Radius],null,[G(fillet.Source)],[],0,
                PartBasics:new(Blend:new([fillet.FirstFaces.Select(PackExact).ToArray(),fillet.SecondFaces.Select(PackExact).ToArray()]))),
            FullRoundFilletRecipe round=>new("full-round-fillet",[],null,[G(round.Source)],[],0,
                PartBasics:new(Blend:new([round.FirstSide.Select(PackExact).ToArray(),round.Centre.Select(PackExact).ToArray(),round.SecondSide.Select(PackExact).ToArray()]))),
            _=>throw new CadMessage("IO.UnsupportedFeatureRecipe","Unsupported feature recipe: "+recipe.GetType().Name,recipe.GetType().Name).Unsupported()
        };
    }
    private static GeometryRecipe ReadPartBasics(PackRecipe r)
    {
        var basics=r.PartBasics??throw new CadMessage("IO.MissingPartBasicsPayload","Missing part basics payload.").Corrupt();
        if(r.Placement is not null||r.Profile is not {Length:0}||r.Operation!=0||r.Holes is not null||r.PolygonHoles is not null||r.MixedCurves is not null||
            r.MixedHoles is not null||r.Islands is not null||r.SplineControls is not null||r.SplineHoles is not null||r.SplineKnots is not null||r.SplineHoleKnots is not null||
            r.Repetition is not null||r.Hole is not null||r.Extrusion is not null||r.Guided is not null||r.FaceFeature is not null||r.RevolveAxis is not null||
            r.HolePattern is not null||r.ExtrusionPattern is not null||r.ContourLocal is not null||r.FaceEdit is not null||r.PathSource is not null)
            throw new CadMessage("IO.UnexpectedPartBasicsCompanion","Unexpected companion data on a part basics recipe.").Corrupt();
        GeometryRecipe recipe;
        switch(r.Kind)
        {
            case "helix" when r.Numbers.Length==0&&r.Sources.Length==0:recipe=ReadHelixValues(basics.Helix!);break;
            case "spring" when r.Numbers.Length==0&&r.Sources.Length==0:
            {
                var spring=basics.Spring!;var helix=ReadHelixValues(basics.Helix!);
                if(spring.Profile is null){recipe=new SpringRecipe(helix,spring.WireDiameter);break;}
                if(spring.Profile.PartBasics is not null||!spring.Profile.Kind.StartsWith("extrude",StringComparison.Ordinal))throw new CadMessage("IO.InvalidSpringProfile","Invalid spring profile.").Corrupt();
                var profile=(ExtrudeRecipe)R(spring.Profile);
                if(profile.Options is not null||profile.Distance!=1)throw new CadMessage("IO.InvalidSpringProfile","Invalid spring profile.").Corrupt();
                recipe=new SpringRecipe(helix,spring.WireDiameter){Profile=profile.Profile,ProfilePlacement=profile.Placement};break;
            }
            case "face-fillet" when r.Numbers.Length==1&&r.Sources.Length==1&&basics.Blend!.Sets is {Length:2} sets&&sets.All(s=>s is not null):
                recipe=new FaceFilletRecipe(G(r.Sources[0]),sets[0].Select(UnpackExact).ToImmutableArray(),sets[1].Select(UnpackExact).ToImmutableArray(),r.Numbers[0]);break;
            case "full-round-fillet" when r.Numbers.Length==0&&r.Sources.Length==1&&basics.Blend!.Sets is {Length:3} sets&&sets.All(s=>s is not null):
                recipe=new FullRoundFilletRecipe(G(r.Sources[0]),sets[0].Select(UnpackExact).ToImmutableArray(),sets[1].Select(UnpackExact).ToImmutableArray(),sets[2].Select(UnpackExact).ToImmutableArray());break;
            default:throw new CadMessage("IO.InvalidPartBasicsRecipe","Invalid part basics recipe.").Corrupt();
        }
        recipe.Validate();return recipe;
    }
}
