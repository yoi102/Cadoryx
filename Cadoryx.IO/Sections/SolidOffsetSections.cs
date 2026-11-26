using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Sections;

internal static partial class MessagePackSections
{
    private static SolidOffsetRecipe ReadSolidOffsetRecipe(PackRecipe value)
    {
        if(value.Numbers is not {Length:1}||value.Placement is not null||value.Sources is not {Length:1}||value.Profile is not {Length:0}||value.Operation is <0 or >3||
            value.Holes is not null||value.PolygonHoles is not null||value.MixedCurves is not null||value.MixedHoles is not null||value.Islands is not null||
            value.SplineControls is not null||value.SplineHoles is not null||value.SplineKnots is not null||value.SplineHoleKnots is not null||
            value.Repetition is not null||value.Hole is not null||value.Extrusion is not null||value.Guided is not null||value.FaceFeature is not null||
            value.RevolveAxis is not null||value.HolePattern is not null||value.ExtrusionPattern is not null)
            throw new CadMessage("IO.UnexpectedSolidOffsetPayloadCompanion","Unexpected solid offset payload or companion.").Corrupt();
        var recipe=new SolidOffsetRecipe(G(value.Sources[0]),value.Numbers[0]){SharpCorners=(value.Operation&1)!=0,Hollow=(value.Operation&2)!=0};recipe.Validate();return recipe;
    }
    private static SurfaceEditRecipe ReadSurfaceEditRecipe(PackRecipe value)
    {
        if(value.Numbers is not {Length:2}||value.Placement is not null||value.Sources is not {Length:>0}||value.Profile is not {Length:0}||
            value.Numbers[1]!=Math.Floor(value.Numbers[1])||Math.Abs(value.Numbers[1])>int.MaxValue||
            value.Holes is not null||value.PolygonHoles is not null||value.MixedCurves is not null||value.MixedHoles is not null||value.Islands is not null||
            value.SplineControls is not null||value.SplineHoles is not null||value.SplineKnots is not null||value.SplineHoleKnots is not null||
            value.Repetition is not null||value.Hole is not null||value.Extrusion is not null||value.Guided is not null||value.FaceFeature is not null||
            value.RevolveAxis is not null||value.HolePattern is not null||value.ExtrusionPattern is not null)
            throw new CadMessage("IO.UnexpectedSurfaceOperationPayloadCompanion","Unexpected surface operation payload or companion.").Corrupt();
        var recipe=new SurfaceEditRecipe((SurfaceEditOperation)value.Operation,value.Sources.Select(G).ToImmutableArray(),value.Numbers[0],(int)value.Numbers[1]);
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }
    internal static ReadOnlyMemory<byte> UpgradeSolidOffsetFeatures(ReadOnlyMemory<byte> bytes)
    {
        if(Read<PackFeaturesV3>(bytes).Features.Any(f=>f.Recipe.Kind=="solid-offset"))
            throw new CadMessage("IO.SolidOffsetLegacyFeatureSchema","Solid offset in legacy feature schema.").Corrupt();
        return bytes;
    }
}
