using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Sections;

internal static partial class MessagePackSections
{
    private static PackMetricThread? Thread(MetricThreadSpec? spec)=>spec is null?null:
        new(spec.Catalog??MetricThreadHoles.Catalog,spec.NominalMm,spec.PitchMm,(int)spec.Hand,spec.Through,spec.DepthMm,(int)spec.Representation,spec.Profile,spec.Size);
    private static MetricThreadSpec? Thread(PackMetricThread? spec)
    {
        if(spec is null)return null;
        // 2026-12-09: a size of the newer thread tables names its catalog and size; the common metric coarse table has no size field.
        bool newer=spec.Catalog is ThreadCatalogs.Metric or ThreadCatalogs.Inch or ThreadCatalogs.Pipe;
        if(spec.Catalog!=MetricThreadHoles.Catalog&&!newer||newer!=(spec.Size is not null))
            throw new CadMessage("IO.UnknownMetricThreadPilotCatalog","Unknown metric thread pilot catalog.").Corrupt();
        var result=new MetricThreadSpec(spec.NominalMm,spec.PitchMm,(ThreadHand)spec.Hand,spec.Through,spec.DepthMm,(ThreadHoleRepresentation)spec.Representation,spec.Profile)
            {Catalog=newer?spec.Catalog:null,Size=spec.Size};
        result.Validate();return result;
    }
    internal static ReadOnlyMemory<byte> UpgradeThreadHoleFeatures(ReadOnlyMemory<byte> bytes)
    {
        // Inspect all recipe companions, including payloads attached to an incompatible kind.
        static void RequireLegacy(PackRecipe r)
        {
            if(r.Hole?.Thread is not null||r.HolePattern?.Hole.Thread is not null)
                throw new CadMessage("IO.ThreadIntentLegacyFeatureSection","Thread intent in a legacy feature section.").Corrupt();
            if(r.ExtrusionPattern is {} p)RequireLegacy(p.Template);
            if(r.Guided?.Sweep is {} sweep)RequireLegacy(sweep.Section);
            foreach(var channel in r.Guided?.Loft?.Channels??[])
                foreach(var profile in channel.Profiles)RequireLegacy(profile);
        }
        foreach(var f in Read<PackFeaturesV3>(bytes).Features)
        {
            var r=f.Recipe;
            RequireLegacy(new(r.Kind,r.Numbers,r.Placement,[],r.Profile,r.Operation,r.Holes,r.PolygonHoles,
                r.MixedCurves,r.MixedHoles,r.Islands,r.SplineControls,r.SplineHoles,r.Repetition,r.Hole,r.Extrusion,
                r.Guided,r.FaceFeature,r.RevolveAxis,r.HolePattern,r.ExtrusionPattern,r.SplineKnots,r.SplineHoleKnots,r.ContourLocal,r.FaceEdit));
        }
        return bytes;
    }
    internal static ReadOnlyMemory<byte> UpgradeThreadHoleDrawings(ReadOnlyMemory<byte> bytes)
    {
        var book=Read<PackDrawingBook>(bytes);
        if(book.Sheets.Any(s=>s.HoleTables?.Any(t=>t.Rows.Any(r=>r.Evidence.Thread is not null))==true))
            throw new CadMessage("IO.ThreadHoleProofLegacyDrawing","Thread hole proof in a legacy drawing section.").Corrupt();
        return bytes;
    }
    internal static ReadOnlyMemory<byte> UpgradeModeledThreadFeatures(ReadOnlyMemory<byte> bytes)
    {
        static void LegacyThread(PackMetricThread? t)
        {
            if(t is not null&&(t.Representation!=0||t.Profile is not null))
                throw new CadMessage("IO.ModeledThreadIntentProfileLegacy","Modeled thread intent or profile in a legacy symbolic-thread feature section.").Corrupt();
        }
        static void Recipe(PackRecipe r)
        {
            LegacyThread(r.Hole?.Thread);LegacyThread(r.HolePattern?.Hole.Thread);
            if(r.ExtrusionPattern is {} p)Recipe(p.Template);
            if(r.Guided?.Sweep is {} sweep)Recipe(sweep.Section);
            foreach(var channel in r.Guided?.Loft?.Channels??[])foreach(var profile in channel.Profiles)Recipe(profile);
        }
        foreach(var f in Read<PackFeaturesV3>(bytes).Features)
        {
            var r=f.Recipe;
            Recipe(new(r.Kind,r.Numbers,r.Placement,[],r.Profile,r.Operation,r.Holes,r.PolygonHoles,
                r.MixedCurves,r.MixedHoles,r.Islands,r.SplineControls,r.SplineHoles,r.Repetition,r.Hole,r.Extrusion,
                r.Guided,r.FaceFeature,r.RevolveAxis,r.HolePattern,r.ExtrusionPattern,r.SplineKnots,r.SplineHoleKnots,r.ContourLocal,r.FaceEdit));
        }
        return bytes;
    }

    internal static ReadOnlyMemory<byte> UpgradeModeledThreadDrawings(ReadOnlyMemory<byte> bytes)
    {
        var book=Read<PackDrawingBook>(bytes);
        if(book.Sheets.Any(s=>s.HoleTables?.Any(t=>t.Rows.Any(r=>r.Evidence.Thread is {} thread&&
            (thread.Representation!=0||thread.Profile is not null)))==true))
            throw new CadMessage("IO.ModeledThreadProofLegacySymbolic","Modeled thread proof in a legacy symbolic-thread drawing section.").Corrupt();
        return bytes;
    }
}
