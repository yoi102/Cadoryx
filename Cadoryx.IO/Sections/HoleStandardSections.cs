using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Sections;

/// <summary>The hole standards, fastener seats, slots and thread features of step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09).</summary>
internal static partial class MessagePackSections
{
    private static bool NewerClearance(string? catalog)=>catalog is ClearanceCatalogs.Metric or ClearanceCatalogs.Inch;
    private static string[]? HoleSeat(HoleSeatSpec? seat)=>seat is null?null:[seat.Catalog,seat.Fastener,seat.Size];
    private static HoleSeatSpec? HoleSeat(string[]? seat)=>seat switch
    {
        null=>null,
        [FastenerSeats.Catalog,{} fastener,{} size]=>new(FastenerSeats.Catalog,fastener,size),
        _=>throw new CadMessage("IO.InvalidHoleSeatPayload","Invalid fastener seat of a hole.").Corrupt()
    };
    private static PackRecipe PackThreadFeature(ThreadFeatureRecipe recipe)=>
        new("thread",[recipe.DiameterMm,recipe.External?1:0],T(recipe.Frame),[G(recipe.Source)],[],0,ThreadFeature:Thread(recipe.Thread));
    private static ThreadFeatureRecipe ReadThreadFeature(PackRecipe r)
    {
        if(r.Numbers is not {Length:2}||r.Numbers[1] is not (0 or 1)||r.Placement is null||r.Sources is not {Length:1}||r.Profile is not {Length:0}||r.Operation!=0||
            r.Holes is not null||r.PolygonHoles is not null||r.MixedCurves is not null||r.MixedHoles is not null||r.Islands is not null||
            r.SplineControls is not null||r.SplineHoles is not null||r.Repetition is not null||r.Hole is not null||r.Extrusion is not null||
            r.Guided is not null||r.FaceFeature is not null||r.RevolveAxis is not null||r.HolePattern is not null||r.ExtrusionPattern is not null||
            r.SplineKnots is not null||r.SplineHoleKnots is not null||r.ContourLocal is not null||r.FaceEdit is not null||r.PathSource is not null||
            r.ThreadFeature?.Catalog is not (ThreadCatalogs.Metric or ThreadCatalogs.Inch or ThreadCatalogs.Pipe))
            throw new CadMessage("IO.InvalidThreadFeature","Invalid thread feature.").Corrupt();
        var result=new ThreadFeatureRecipe(G(r.Sources[0]),T(r.Placement),r.Numbers[0],r.Numbers[1]==1,Thread(r.ThreadFeature)!);
        result.Validate();return result;
    }
}
