using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Drawings;
using Cadoryx.NativeOcct.Topology;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// 2026-12-10: stepped and aligned sections (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), from exact BRep booleans only. Each cutting
/// segment cuts a face bounded to its own band (stepped) or half-plane (aligned) out of every solid; the cut is moved square to the planes
/// onto the plane of the first segment (stepped) or turned about the axis through the centre into it (aligned, gp_Trsf), and the cuts of
/// one solid are fused and unified, so no line is drawn where the plane steps or bends and the material goes on (ISO 128-44), while the
/// outline stays where the joined cut ends. Every solid's joined cut is hatched as a straight section's is.
/// </summary>
public sealed partial class OcctGeometryKernel : ISectionPathDrawingKernel
{
    private sealed record PathPiece(int Segment,Shape Face,Vector3d PlanePoint,Vector3d PlaneNormal,RigidTransform3d Move);

    public Task<DrawingProjectionResult> ProjectSectionPathAsync(IReadOnlyList<GeometryInstance> instances,DrawingSectionPath path,Vector3d normal,
        double offsetMm,IAssetStore assets,CancellationToken token=default,IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns=null)
    {
        ArgumentNullException.ThrowIfNull(path);DrawingSectionPaths.Check(path,normal,offsetMm);
        var inputs=ReviewInputs(instances,1,256);
        var patterns=sectionHatchPatterns?.ToArray()??inputs.Select((_,index)=>new SectionHatchPattern(index%2==0?45:135,2.5)).ToArray();
        if(patterns.Length!=inputs.Length||patterns.Any(p=>p is null||!double.IsFinite(p.AngleDegrees)||p.AngleDegrees is <0 or >=180||
           !double.IsFinite(p.SpacingMm)||p.SpacingMm<=0||p.SpacingMm>1e9))
            throw CadMessage.Failure("Kernel.BrokenOutHatchPatternsInvalid","Invalid source-aligned section hatch patterns.");
        return Run(()=>
        {
            var shapes=new List<Shape>();var pieces=new List<PathPiece>();var outlines=new List<Shape>();
            try
            {
                foreach(var input in inputs){token.ThrowIfCancellationRequested();shapes.Add(WorldShape(input,assets));}
                var corners=new List<Vector3d>();
                foreach(var shape in shapes)
                {
                    var b=shape.GetBoundingBox();
                    foreach(double x in new[]{b.Minimum.X,b.Maximum.X})foreach(double y in new[]{b.Minimum.Y,b.Maximum.Y})foreach(double z in new[]{b.Minimum.Z,b.Maximum.Z})
                        corners.Add(new(x,y,z));
                }
                double margin=Math.Max(1,(corners.Aggregate((a,c)=>new(Math.Max(a.X,c.X),Math.Max(a.Y,c.Y),Math.Max(a.Z,c.Z)))-
                    corners.Aggregate((a,c)=>new(Math.Min(a.X,c.X),Math.Min(a.Y,c.Y),Math.Min(a.Z,c.Z)))).Length*.01);
                var depth=path.Direction;
                double depthLow=corners.Min(p=>p.Dot(depth))-margin,depthHigh=corners.Max(p=>p.Dot(depth))+margin;
                // A face square to the planes' common line (the parent's viewing direction), reaching past the model along it.
                Shape Face(Vector3d start,Vector3d way,double from,double to)
                {
                    using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();
                    foreach(var (s,t) in new[]{(from,depthLow),(to,depthLow),(to,depthHigh),(from,depthHigh)})
                    {
                        var p=start+way*s+depth*(t-start.Dot(depth));
                        using var point=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);polygon.Add(point);
                    }
                    polygon.Close();using var wire=polygon.Wire();
                    using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
                    if(!maker.IsDone())throw CadMessage.Failure("Kernel.SectionPathFaceFailed","The cutting face of a stepped or aligned section could not be made.");
                    return maker.Face();
                }
                if(path.Kind==DrawingSectionPathKind.Stepped)
                {
                    var along=DrawingSectionPaths.Along(path);
                    double low=corners.Min(p=>p.Dot(along))-margin,high=corners.Max(p=>p.Dot(along))+margin;
                    var bands=DrawingSectionPaths.Bands(path,normal,offsetMm);
                    for(int k=0;k<bands.Length;k++)
                    {
                        var band=bands[k];double from=Math.Max(band.From,low),to=Math.Min(band.To,high);
                        if(to<=from)throw Misses(2*k+1);
                        var start=normal*band.OffsetMm;
                        pieces.Add(new(2*k+1,Face(start,along,from,to),start,normal,new(normal*(offsetMm-band.OffsetMm),Quaterniond.Identity)));
                    }
                }
                else
                {
                    var turn=DrawingSectionPaths.TurnOf(path);double reach=corners.Max(p=>(p-turn.Centre).Length)+margin;
                    pieces.Add(new(1,Face(turn.Centre,turn.Kept,0,reach),turn.Centre,normal,RigidTransform3d.Identity));
                    // Wound the other way, so once turned it faces as the first does and the two join into one region.
                    pieces.Add(new(2,Face(turn.Centre,turn.Turned,reach,0),turn.Centre,turn.Turned.Cross(depth).Normalized(),turn.Transform()));
                }
                var axes=DrawingProjectionAxes.Of(DrawingViewKind.Section,normal);
                var strokes=ImmutableArray.CreateBuilder<DrawingStroke>();var cut=new bool[pieces.Count];
                for(int index=0;index<shapes.Count;index++)
                {
                    token.ThrowIfCancellationRequested();var shape=shapes[index];
                    var solids=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
                    try
                    {
                        // Open sheets and faces outside every solid draw only their section lines, as in a straight section.
                        int solidFaces=solids.Sum(s=>s.GetTopologySummary().UniqueCounts.FaceCount);
                        if(shape.GetTopologySummary().UniqueCounts.FaceCount>solidFaces)
                            for(int p=0;p<pieces.Count;p++)
                            {
                                var piece=pieces[p];
                                using var origin=new global::OCCT.gp_Pnt(piece.PlanePoint.X,piece.PlanePoint.Y,piece.PlanePoint.Z);
                                using var direction=new global::OCCT.gp_Dir(piece.PlaneNormal.X,piece.PlaneNormal.Y,piece.PlaneNormal.Z);
                                using var plane=new global::OCCT.gp_Pln(origin,direction);
                                using var section=TechnicalDrawing.CreateSection(shape,plane,false);
                                using var inside=piece.Face.Common(section);
                                if(inside.GetTopologySummary().UniqueCounts.EdgeCount==0)continue;
                                cut[p]=true;outlines.Add(Moved(inside,piece.Move));
                            }
                        foreach(var solid in solids)
                        {
                            var regions=new List<Shape>();
                            try
                            {
                                for(int p=0;p<pieces.Count;p++)
                                {
                                    token.ThrowIfCancellationRequested();
                                    using var region=solid.Common(pieces[p].Face);
                                    if(region.GetTopologySummary().UniqueCounts.FaceCount==0)continue;
                                    cut[p]=true;regions.Add(Moved(region,pieces[p].Move));
                                }
                                if(regions.Count==0)continue;
                                var joined=Join(regions);
                                try
                                {
                                    if(!NativeBrep.IsValid(joined))throw CadMessage.Failure("Kernel.SectionRegionInvalidTopology","Section material region has invalid topology.");
                                    outlines.Add(UniqueEdges(joined));
                                    if(patterns[index].Enabled)Hatch(joined,patterns[index],axes,normal*offsetMm,strokes,token);
                                }
                                finally{joined.Dispose();}
                            }
                            finally{foreach(var region in regions)region.Dispose();}
                        }
                    }
                    finally{foreach(var solid in solids)solid.Dispose();}
                }
                for(int p=0;p<pieces.Count;p++)if(!cut[p])throw Misses(pieces[p].Segment);
                var projection=new DrawingProjection(new(0,0,0),new(normal.X,normal.Y,normal.Z),Math.Abs(normal.Z)<.9?new(0,0,1):new(0,1,0));
                DrawingNativeStarted?.Invoke();
                var contour=Project(outlines,projection,token);
                if(contour.Strokes.Length+strokes.Count>100000)
                    throw CadMessage.Failure("Kernel.SectionProjectionStrokeBudget","Section projection exceeds its combined stroke budget.");
                return contour with{Strokes=contour.Strokes.AddRange(strokes)};
            }
            finally{foreach(var shape in shapes.Concat(outlines).Concat(pieces.Select(p=>p.Face)))shape?.Dispose();}
        },token);
    }

    private static CadValidationException Misses(int segment)=>
        CadMessage.Failure("Kernel.SectionPathSegmentMissesPart",$"Segment {segment} of the cutting line misses the part.",segment);

    private static Shape Moved(Shape shape,RigidTransform3d move)
    {
        if(move==RigidTransform3d.Identity)return new Shape(shape);
        using var transform=OcctGeometryBridge.ToNative(move);return shape.Transformed(transform);
    }

    /// <summary>The cuts of one solid fused into one region, coplanar neighbours unified so the line between them goes.</summary>
    private static Shape Join(List<Shape> regions)
    {
        var joined=new Shape(regions[0]);
        for(int i=1;i<regions.Count;i++){var next=joined.Fuse(regions[i]);joined.Dispose();joined=next;}
        if(regions.Count==1)return joined;
        using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(joined,true,true))
        {
            unify.Build();var unified=unify.Shape();
            if(!unified.IsNull()){joined.Dispose();joined=unified;}else unified.Dispose();
        }
        return joined;
    }

    /// <summary>Each edge of <paramref name="shape"/> once, though two faces share it.</summary>
    private static Shape UniqueEdges(Shape shape)
    {
        using var edges=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        global::OCCT.TopExp.MapShapes(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,edges);
        using var compound=new global::OCCT.TopoDS_Compound();using var builder=new global::OCCT.TopoDS_Builder();
        builder.MakeCompound(compound);using var alias=new Shape(compound);
        for(int index=1;index<=edges.Extent();index++){using var edge=edges.FindKey(index);builder.Add(alias,edge);}
        return new Shape(compound);
    }

    /// <summary>The hatch lines of a joined cut on the plane through <paramref name="origin"/>, as a straight section draws them.</summary>
    private static void Hatch(Shape region,SectionHatchPattern pattern,DrawingProjectionAxes axes,Vector3d origin,
        ImmutableArray<DrawingStroke>.Builder strokes,CancellationToken token)
    {
        var u=axes.Right;var v=axes.Up;double spacing=pattern.SpacingMm;
        var b=region.GetBoundingBox();var points=new List<Point2d>();
        foreach(double x in new[]{b.Minimum.X,b.Maximum.X})foreach(double y in new[]{b.Minimum.Y,b.Maximum.Y})foreach(double z in new[]{b.Minimum.Z,b.Maximum.Z})
        {var p=new Vector3d(x,y,z)-origin;points.Add(new(p.Dot(u),p.Dot(v)));}
        double minX=points.Min(p=>p.X),maxX=points.Max(p=>p.X),minY=points.Min(p=>p.Y),maxY=points.Max(p=>p.Y);
        double margin=Math.Max(1,Math.Max(maxX-minX,maxY-minY)*.01);
        double angle=pattern.AngleDegrees*Math.PI/180,dx=Math.Cos(angle),dy=Math.Sin(angle),nx=-dy,ny=dx;
        double minQ=points.Min(p=>p.X*nx+p.Y*ny),maxQ=points.Max(p=>p.X*nx+p.Y*ny);
        double minT=points.Min(p=>p.X*dx+p.Y*dy)-margin,maxT=points.Max(p=>p.X*dx+p.Y*dy)+margin;
        double first=Math.Ceiling(minQ/spacing),last=Math.Floor(maxQ/spacing);
        if(!double.IsFinite(first)||!double.IsFinite(last)||last-first+1>4096)
            throw CadMessage.Failure("Kernel.SectionHatchingTooManyLines","Section hatching exceeds 4096 lines per solid.");
        if(last<first)return;
        Vector3d World(double x,double y)=>origin+u*x+v*y;
        using var compound=new global::OCCT.TopoDS_Compound();using var builder=new global::OCCT.TopoDS_Builder();
        builder.MakeCompound(compound);using var alias=new Shape(compound);
        for(double line=first;line<=last;line++)
        {
            token.ThrowIfCancellationRequested();double q=line*spacing;
            var a=World(nx*q+dx*minT,ny*q+dy*minT);var c=World(nx*q+dx*maxT,ny*q+dy*maxT);
            using var start=new global::OCCT.gp_Pnt(a.X,a.Y,a.Z);using var end=new global::OCCT.gp_Pnt(c.X,c.Y,c.Z);
            using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(start,end);using var edge=maker.Edge();builder.Add(alias,edge);
        }
        using var candidates=new Shape(compound);
        using var clipped=region.Common(candidates);
        foreach(var line in TechnicalDrawing.CopyPolylines(clipped,2))
        {
            token.ThrowIfCancellationRequested();
            if(strokes.Count>=100000)throw CadMessage.Failure("Kernel.SectionHatchingStrokeBudget","Section hatching exceeds its stroke budget.");
            if(line.Points.Count!=2)throw CadMessage.Failure("Kernel.SectionHatchClippingNotStraight","Section hatch clipping did not return straight edges.");
            strokes.Add(new(DrawingLineKind.SectionHatch,false,[..line.Points.Select(p=>
                new Point2d(new Vector3d(p.X,p.Y,p.Z).Dot(u),new Vector3d(p.X,p.Y,p.Z).Dot(v)))]));
        }
    }
}
