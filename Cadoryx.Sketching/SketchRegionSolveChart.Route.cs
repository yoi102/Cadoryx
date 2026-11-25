using Cadoryx.Db;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Sketching;

/// <summary>How the whole-region offsets of a sketch take part in its solve, and why the faster proved forms were not possible.</summary>
public enum SketchRegionRoute
{
    /// <summary>No live region offset.</summary>
    None=0,
    /// <summary>Every offset corner is a proved smooth joint (by a relation, or because its curves are a proved offset): solved without the native operation.</summary>
    Natural=1,
    /// <summary>Some offsets are natural, the others native; they meet, if at all, only in generated points.</summary>
    Mixed=2,
    /// <summary>All native: no loop has only corners with a tangency or curvature relation.</summary>
    NativeCorners=3,
    /// <summary>All native: an offset is made from a curve of another offset that would be solved the other way, directly or through further expressions.</summary>
    NativeSharedGeometry=4,
    /// <summary>All native: the offsets share points in a way that is not proved.</summary>
    NativeUnprovedPoints=5
}

internal sealed partial class SketchRegionSolveChart
{
    internal static SketchRegionRoute Route(CadSketch sketch)
    {
        var active=sketch.RegionOffsets.Where(g=>!g.IsFrozen).ToArray();
        if(active.Length==0)return SketchRegionRoute.None;
        if(TryCreateForAllEquations(sketch) is {} chart)return chart.IsComplete?SketchRegionRoute.Natural:SketchRegionRoute.Mixed;
        bool hasNatural=false;var selected=new HashSet<Guid>();
        foreach(var group in active)if(ProveGroup(sketch,group,out bool natural)){selected.Add(group.Id);hasNatural|=natural;}
        if(!hasNatural)return SketchRegionRoute.NativeCorners;
        var owners=sketch.RegionOffsets.SelectMany(g=>g.Loops.SelectMany(l=>l.Outputs).Select(o=>(o.Curve,g.Id))).ToDictionary(p=>p.Curve,p=>p.Id);
        foreach(var group in active)
            foreach(var source in group.Sources.SelectMany(l=>l))
            {
                var entity=source.Entity;
                for(int depth=0;depth<SketchCurveExpressionGeometry.MaximumDepth;depth++)
                {
                    if(owners.TryGetValue(entity,out var owner))
                    {
                        if(selected.Contains(owner)!=selected.Contains(group.Id))return SketchRegionRoute.NativeSharedGeometry;
                        break;
                    }
                    if(sketch.ExpressionCurves.SingleOrDefault(e=>e.Id==entity)?.Source is not {IsFrozen:false} next)break;
                    entity=next.Entity;
                }
            }
        return SketchRegionRoute.NativeUnprovedPoints;
    }
}
