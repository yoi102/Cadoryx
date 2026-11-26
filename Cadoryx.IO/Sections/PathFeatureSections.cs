using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.IO.Sections;

/// <summary>Curve-driven patterns and ribs: a source body, a sketch path (its curves, plane and sketch selection) and numbers.</summary>
internal static partial class MessagePackSections
{
    private static PackSketchPathReference? PackPathSource(SketchPathReference? path)=>path is null?null:
        new(path.Sketch.Value,path.Revision,path.Edges.Select(e=>e.Entity.Value).ToArray(),path.Edges.Select(e=>e.Reverse).ToArray());

    private static PackRecipe PackPathFeature(GeometryRecipe recipe)
    {
        recipe.Validate();
        var (kind,numbers,source,path)=recipe switch
        {
            CurvePatternRecipe p=>("curve-pattern",new double[]{p.Count,p.AlignToCurve?1:0,p.Fuse?1:0},p.Source,p.Path),
            RibRecipe r=>("rib",new double[]{r.Thickness,r.Flip?1:0},r.Source,r.Path),
            _=>throw new NotSupportedException("Not a path feature.")
        };
        return new(kind,numbers,T(path.Placement),[G(source)],[],0,MixedCurves:path.Curves.Select(PackCurve).ToArray(),PathSource:PackPathSource(path.Source));
    }

    private static bool IsPathFeature(string kind)=>kind is "curve-pattern" or "rib";

    private static GeometryRecipe ReadPathFeature(PackRecipe r)
    {
        if(r.Placement is null||r.Sources.Length!=1||r.Profile.Length!=0||r.Operation!=0||r.MixedCurves is not {Length:>=1 and <=256}||
           r.Holes is not null||r.PolygonHoles is not null||r.MixedHoles is not null||r.Islands is not null||r.SplineControls is not null||
           r.SplineHoles is not null||r.Repetition is not null||r.Hole is not null||r.Extrusion is not null||r.Guided is not null||
           r.FaceFeature is not null||r.RevolveAxis is not null||r.HolePattern is not null||r.ExtrusionPattern is not null||
           r.SplineKnots is not null||r.SplineHoleKnots is not null||r.ContourLocal is not null||r.FaceEdit is not null)
            throw new CadMessage("IO.InvalidPathFeaturePayload","Invalid path feature payload.").Corrupt();
        SketchPathReference? source=null;
        if(r.PathSource is {} p)
        {
            if(p.Entities is not {Length:>=1 and <=256}||p.Reverse is null||p.Reverse.Length!=p.Entities.Length)
                throw new CadMessage("IO.InvalidPathFeatureSketchSelection","Invalid path feature sketch selection.").Corrupt();
            source=new(new(p.Sketch),p.Revision,p.Entities.Select((id,i)=>new SketchPathEdge(new(id),p.Reverse[i])).ToImmutableArray());
        }
        var path=new SweepPath(r.MixedCurves.Select(ReadCurve).ToImmutableArray(),T(r.Placement)){Source=source};
        GeometryRecipe recipe=r.Kind switch
        {
            "curve-pattern" when r.Numbers is [var count,var align and (0 or 1),var fuse and (0 or 1)]&&count==Math.Floor(count)=>
                new CurvePatternRecipe(G(r.Sources[0]),path,(int)count,align==1,fuse==1),
            "rib" when r.Numbers is [var thickness,var flip and (0 or 1)]=>new RibRecipe(G(r.Sources[0]),path,thickness,flip==1),
            _=>throw new CadMessage("IO.InvalidPathFeatureParameters","Invalid path feature parameters.").Corrupt()
        };
        recipe.Validate();return recipe;
    }
}
