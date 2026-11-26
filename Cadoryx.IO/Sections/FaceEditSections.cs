using System.Collections.Immutable;
using Cadoryx.Db;
using MessagePack;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Sections;

[MessagePackObject]
public sealed record PackFaceEdit([property:Key(0)] PackExactTopologySelection[] Faces,[property:Key(1)] double? Distance=null,[property:Key(2)] double[]? Normal=null,[property:Key(3)] double[]? Move=null);

internal static partial class MessagePackSections
{
    private static PackRecipe PackFaceEditRecipe(PlanarPushPullRecipe value)
    {value.Validate();return new("planar-push-pull",[],null,[G(value.Source)],[],0,FaceEdit:new([PackExact(value.Face)],value.Distance,[value.OutwardNormal.X,value.OutwardNormal.Y,value.OutwardNormal.Z]));}
    private static PackRecipe PackFaceEditRecipe(DefeatureRecipe value)
    {value.Validate();return new("defeature",[],null,[G(value.Source)],[],0,FaceEdit:new(value.Faces.Select(PackExact).ToArray()));}
    private static PackRecipe PackFaceEditRecipe(FaceOffsetRecipe value)
    {value.Validate();return new("face-offset",[],null,[G(value.Source)],[],0,FaceEdit:new(value.Faces.Select(PackExact).ToArray(),value.Distance,Move:value.Move is {} m?[(int)m.Kind,m.Vector.X,m.Vector.Y,m.Vector.Z,m.Origin.X,m.Origin.Y,m.Origin.Z,m.Direction.X,m.Direction.Y,m.Direction.Z,m.Angle,m.Radius,..m.Kind==FaceMoveKind.ControlPoint?new double[]{m.Pole}:[]]:null));}
    private static GeometryRecipe ReadFaceEditRecipe(PackRecipe value)
    {
        if(value.Numbers is not {Length:0}||value.Placement is not null||value.Sources is not {Length:1}||value.Profile is not {Length:0}||value.Operation!=0||
            value.Holes is not null||value.PolygonHoles is not null||value.MixedCurves is not null||value.MixedHoles is not null||value.Islands is not null||
            value.SplineControls is not null||value.SplineHoles is not null||value.SplineKnots is not null||value.SplineHoleKnots is not null||
            value.Repetition is not null||value.Hole is not null||value.Extrusion is not null||value.Guided is not null||value.FaceFeature is not null||
            value.RevolveAxis is not null||value.HolePattern is not null||value.ExtrusionPattern is not null||value.ContourLocal is not null||
            value.FaceEdit?.Faces is not {Length:>=1 and <=256} faces||faces.Any(f=>f is null))throw new CadMessage("IO.UnexpectedFaceEditCompanion","Unexpected face-edit companion.").Corrupt();
        var edit=value.FaceEdit;GeometryRecipe recipe;if(edit.Move is not null&&value.Kind!="face-offset")throw new CadMessage("IO.UnexpectedFaceMovePayload","Unexpected face move payload.").Corrupt();
        if(value.Kind=="planar-push-pull"&&faces.Length==1&&edit.Distance is {} distance&&edit.Normal is {Length:3} normal)
            recipe=new PlanarPushPullRecipe(G(value.Sources[0]),UnpackExact(faces[0]),distance,new(normal[0],normal[1],normal[2]));
        else if(value.Kind=="defeature"&&edit.Distance is null&&edit.Normal is null)
            recipe=new DefeatureRecipe(G(value.Sources[0]),faces.Select(UnpackExact).ToImmutableArray());
        else if(value.Kind=="face-offset"&&edit.Distance is {} offset&&edit.Normal is null)
            recipe=new FaceOffsetRecipe(G(value.Sources[0]),faces.Select(UnpackExact).ToImmutableArray(),offset){Move=edit.Move switch
            {
                null=>null,{Length:12} v when v[0] is 0 or 1 or 2=>new((FaceMoveKind)(int)v[0],new(v[1],v[2],v[3]),new(v[4],v[5],v[6]),new(v[7],v[8],v[9]),v[10],v[11]),
                {Length:13} v when v[0]==3&&v[12]==Math.Floor(v[12])&&v[12] is >=0 and <1_000_000=>new(FaceMoveKind.ControlPoint,new(v[1],v[2],v[3]),new(v[4],v[5],v[6]),new(v[7],v[8],v[9]),v[10],v[11],(int)v[12]),
                _=>throw new CadMessage("IO.InvalidFaceMovePayload","Invalid face move payload.").Corrupt()
            }};
        else throw new CadMessage("IO.InvalidFaceEditFamilyPayload","Invalid face-edit family payload.").Corrupt();
        recipe.Validate();return recipe;
    }
    internal static ReadOnlyMemory<byte> UpgradeFaceEditFeatures(ReadOnlyMemory<byte> bytes)
    {
        static bool Contains(PackRecipe r)=>r.FaceEdit is not null||r.Kind is "planar-push-pull" or "defeature"||
            r.ExtrusionPattern is {} pattern&&Contains(pattern.Template)||r.Guided?.Sweep is {} sweep&&Contains(sweep.Section)||
            r.Guided?.Loft is {} loft&&loft.Channels.Any(c=>c.Profiles.Any(Contains));
        if(Read<PackFeaturesV3>(bytes).Features.Any(f=>f.Recipe.FaceEdit is not null||f.Recipe.Kind is "planar-push-pull" or "defeature"||
            f.Recipe.ExtrusionPattern is {} pattern&&Contains(pattern.Template)||f.Recipe.Guided?.Sweep is {} sweep&&Contains(sweep.Section)||
            f.Recipe.Guided?.Loft is {} loft&&loft.Channels.Any(c=>c.Profiles.Any(Contains))))throw new CadMessage("IO.FaceEditingLegacyFeatureSchema","Face editing in legacy feature schema.").Corrupt();
        return bytes;
    }
}
