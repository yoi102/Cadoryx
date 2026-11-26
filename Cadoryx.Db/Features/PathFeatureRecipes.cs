using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Features;

/// <summary>
/// Copies of a body along a sketch curve, as the curve-driven pattern of other CAD applications: <see cref="Count"/>
/// copies (the body itself first) at equal distances along <see cref="Path"/>, each moved by how far its point is from
/// the curve start and, with <see cref="AlignToCurve"/>, turned in the sketch plane as the curve turns.
/// </summary>
public sealed record CurvePatternRecipe(GeometryAssetRef Source,SweepPath Path,int Count,bool AlignToCurve,bool Fuse=false) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();Path?.Validate();
        if(Path is null)throw CadMessage.Failure("Db.CurvePatternNeedsSketchCurve","A curve pattern needs a sketch curve.");
        if(Path.Curves.Any(c=>c.Expression is not null))throw CadMessage.Failure("Db.CurvePatternFollowsLinesArcs","A curve pattern follows lines, arcs and splines, not expression curves.");
        if(Count is <2 or >256)throw CadMessage.Failure("Db.CurvePattern2256Copies","A curve pattern has 2 to 256 copies.");
    }
    public CurvePatternRecipe Refresh(DocumentSnapshot doc,DefinitionId part)=>
        Path.Source is {} source&&doc.Sketches.ContainsKey(source.Sketch)?this with{Path=source.Resolve(doc,part,refresh:true)}:this;
}

/// <summary>
/// A rib, as in other CAD applications: an open chain of sketch lines thickened by <see cref="Thickness"/> about the sketch
/// plane and filled out on one side of the lines (the left of their direction, or the right when <see cref="Flip"/>)
/// until it meets <see cref="Source"/>, then united with it.
/// </summary>
public sealed record RibRecipe(GeometryAssetRef Source,SweepPath Path,double Thickness,bool Flip) : GeometryRecipe
{
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    public override void Validate()
    {
        Source.Validate();
        if(Path is null)throw CadMessage.Failure("Db.RibNeedsSketchLines","A rib needs sketch lines.");
        Path.Validate();
        if(Path.Curves.Any(c=>c.Middle is not null||c.BezierControl is not null||!c.SplineControls.IsEmpty||c.Ellipse is not null||
            c.Freeform is not null||c.Expression is not null))
            throw CadMessage.Failure("Db.RibDrawnStraightSketchLines","A rib is drawn with straight sketch lines.");
        for(int i=1;i<Path.Curves.Length;i++)
            if(double.Hypot(Path.Curves[i].Start.X-Path.Curves[i-1].End.X,Path.Curves[i].Start.Y-Path.Curves[i-1].End.Y)>1e-7)
                throw CadMessage.Failure("Db.RibLinesJoinEndEnd","The rib lines must join end to end.");
        if(!double.IsFinite(Thickness)||Thickness<=1e-6||Thickness>1e5)throw CadMessage.Failure("Db.RibThicknessPositive","The rib thickness must be positive.");
    }
    public RibRecipe Refresh(DocumentSnapshot doc,DefinitionId part)=>
        Path.Source is {} source&&doc.Sketches.ContainsKey(source.Sketch)?this with{Path=source.Resolve(doc,part,refresh:true)}:this;
}

/// <summary>The drawn (not construction) curves of a sketch put end to end, as the path of a curve pattern or rib.</summary>
public static class SketchPaths
{
    /// <param name="startNear">Where an open chain should start: the end nearest this point (sketch coordinates); otherwise the end with the smaller X.</param>
    public static SketchPathReference Chain(CadSketch sketch,bool linesOnly,Point2d? startNear=null)
    {
        var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        var curves=sketch.Lines.Where(l=>!l.IsConstruction).Select(l=>(l.Id,l.Start,l.End)).ToList();
        if(!linesOnly)
        {
            curves.AddRange(sketch.Arcs.Where(a=>!a.IsConstruction).Select(a=>(a.Id,a.Start,a.End)));
            curves.AddRange(sketch.Beziers.Where(b=>!b.IsConstruction).Select(b=>(b.Id,b.Start,b.End)));
            curves.AddRange(sketch.Splines.Where(s=>!s.IsConstruction&&s.Controls.Length>=2).Select(s=>(s.Id,s.Controls[0],s.Controls[^1])));
        }
        if(curves.Count==0)throw linesOnly?CadMessage.Failure("Db.DrawRibLines","Draw the rib lines in the sketch."):CadMessage.Failure("Db.DrawPatternCurve","Draw the pattern curve in the sketch.");
        // Ends meet at a shared point or at the same position.
        bool Same(SketchEntityId a,SketchEntityId b)=>a==b||double.Hypot(points[a].X-points[b].X,points[a].Y-points[b].Y)<1e-7;
        int Degree(SketchEntityId p)=>curves.Count(c=>Same(c.Start,p))+curves.Count(c=>Same(c.End,p));
        var ends=curves.SelectMany(c=>new[]{c.Start,c.End}).Where(p=>Degree(p)==1).ToArray();
        if(curves.SelectMany(c=>new[]{c.Start,c.End}).Any(p=>Degree(p)>2)||ends.Length is not (0 or 2))
            throw CadMessage.Failure("Db.SketchCurvesFormChainWithout","The sketch curves must form one chain without branches.");
        var remaining=curves.ToList();var edges=new List<SketchPathEdge>();
        var at=ends.Length!=2?remaining[0].Start:startNear is {} near?
            ends.OrderBy(p=>double.Hypot(points[p].X-near.X,points[p].Y-near.Y)).First():ends.OrderBy(p=>points[p].X).ThenBy(p=>points[p].Y).First();
        while(remaining.Count>0)
        {
            var next=remaining.FindIndex(c=>Same(c.Start,at)||Same(c.End,at));
            if(next<0)throw CadMessage.Failure("Db.SketchCurvesFormChainWithoutGaps","The sketch curves must form one chain without gaps.");
            var c=remaining[next];remaining.RemoveAt(next);bool reverse=!Same(c.Start,at);
            edges.Add(new(c.Id,reverse));at=reverse?c.Start:c.End;
        }
        return new(sketch.Id,sketch.Revision,[..edges]);
    }
}
