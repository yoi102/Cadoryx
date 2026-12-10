using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): edge flanges on straight edges of a sheet-metal body
/// (<see cref="SheetMetalEdgeFlangeRecipe"/>). Each flange is built in a frame of its edge as the base flange's are
/// (<see cref="SheetMetalShape"/>): x along the edge, y into the sheet, z toward the side the flange rises to, the sheet at z ∈ [0, T]. The
/// sheet is trimmed back by the bend's setback, reliefs are cut beside bend ends where the sheet goes on, the bend revolves the trimmed end
/// face about its axis and the wall continues it; flanges of the feature meeting at a corner of one face run their walls on to the corner's
/// bisector, less half the mitre gap. Exact or refused: the trimmed sheet must be all there, no flange may touch the body beside it, and the
/// result's volume must be the trimmed body's and the flanges' added up.
/// </summary>
public sealed partial class OcctGeometryKernel : ISheetMetalEdgeReader
{
    private sealed record SheetEdge(int Index,Vector3d Start,Vector3d End,Vector3d Normal)
    {
        public double Length=>(End-Start).Length;
        public Vector3d Direction=>(End-Start)/Length;
    }
    /// <summary>The sheet's thickness and the edges flanges can stand on; <paramref name="Other"/> holds edges of the same kind beside a
    /// side face of another thickness, with that thickness.</summary>
    private sealed record SheetEdgeSet(double Thickness,string Fingerprint,List<SheetEdge> Edges,Dictionary<int,double> Other);
    private const double FlangeContactProbe=1e-3;

    public Task<SheetMetalEdge> ReadSheetMetalEdgeAsync(GeometryAssetRef geometry,int fullTopologyIndex,string fingerprint,IAssetStore assets,
        CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();geometry.Validate();
        using var shape=OcctGeometryBridge.ReadShape(geometry,assets);
        var sheet=ReadSheetEdges(shape,token);
        if(sheet.Fingerprint!=fingerprint)throw PickedEdgeChanged();
        var edge=SheetEdgeAt(sheet,fullTopologyIndex);
        return new SheetMetalEdge(edge.Index,edge.Start,edge.End,edge.Normal,sheet.Thickness,HistoryAdapterVersion);
    },token);

    public Task<ImmutableArray<SheetMetalFlangeEdge>?> FollowSheetMetalEdgesAsync(SheetMetalEdgeFlangeRecipe recipe,IAssetStore assets,CancellationToken token=default)
        =>Run<ImmutableArray<SheetMetalFlangeEdge>?>(()=>
    {
        token.ThrowIfCancellationRequested();recipe.Source.Validate();
        if(recipe.Edges.IsDefaultOrEmpty)return null;
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        SheetEdgeSet sheet;
        try{sheet=ReadSheetEdges(shape,token);}
        catch(CadValidationException){return null;}
        var result=ImmutableArray.CreateBuilder<SheetMetalFlangeEdge>(recipe.Edges.Length);
        foreach(var stored in recipe.Edges)
        {
            if(stored is null)return null;
            var u=stored.Direction;
            bool Same(SheetEdge e)=>e.Normal.Dot(stored.Normal)>1-1e-9&&e.Direction.Dot(u)>1-1e-9;
            double Off(Vector3d p){var d=p-stored.Start;return(d-u*d.Dot(u)).Length;}
            var on=sheet.Edges.Where(e=>Same(e)&&Off(e.Start)<=1e-6&&Off(e.End)<=1e-6&&
                Math.Min((e.End-stored.Start).Dot(u),stored.Length)-Math.Max((e.Start-stored.Start).Dot(u),0)>1e-6).ToList();
            SheetEdge? found=on.Count switch
            {
                1=>on[0],
                0=>sheet.Edges.FirstOrDefault(e=>e.Index==stored.Edge.FullTopologyIndex&&Same(e)),
                _=>null
            };
            if(found is null)return null;
            result.Add(new(stored.Edge with{Revision=recipe.Source.Revision,Asset=recipe.Source.AssetId,Fingerprint=sheet.Fingerprint,FullTopologyIndex=found.Index},
                found.Start,found.End,found.Normal));
        }
        if(result.Select(e=>e.Edge.FullTopologyIndex).Distinct().Count()!=result.Count)return null;
        return result.MoveToImmutable();
    },token);

    /// <summary>Every edge of <paramref name="geometry"/> an edge flange can stand on, with the fingerprint of its topology.</summary>
    internal Task<(string Fingerprint,IReadOnlyList<SheetMetalEdge> Edges)> SheetMetalEdgesAsync(GeometryAssetRef geometry,IAssetStore assets,CancellationToken token=default)
        =>Run<(string,IReadOnlyList<SheetMetalEdge>)>(()=>
    {
        using var shape=OcctGeometryBridge.ReadShape(geometry,assets);var sheet=ReadSheetEdges(shape,token);
        return (sheet.Fingerprint,sheet.Edges.Select(e=>new SheetMetalEdge(e.Index,e.Start,e.End,e.Normal,sheet.Thickness,HistoryAdapterVersion)).ToArray());
    },token);

    /// <summary>Whether a face that is not a plane by type (a side face swept along a straight edge, or a spline) lies in the plane through
    /// <paramref name="point"/> with <paramref name="normal"/>, sampled on a 5 × 5 grid of its parameters.</summary>
    private static bool Flat(Shape face,Vector3d point,Vector3d normal)
    {
        var grid=new List<Cadoryx.NativeOcct.Sketches.SketchPoint2d>(25);
        for(int i=0;i<5;i++)for(int j=0;j<5;j++)grid.Add(new(.1+.2*i,.1+.2*j));
        try
        {
            return SurfaceModeling.EvaluateMany(face,grid,normalized:true).All(p=>p.Normal is {} m&&V(m).Normalized().Dot(normal)>1-1e-12&&
                Math.Abs((V(p.Point)-point).Dot(normal))<=1e-7);
        }
        catch(ArgumentException){return false;}
    }

    private static CadValidationException PickedEdgeChanged()=>
        CadMessage.Failure("Kernel.EdgeFlangePickedEdgeChanged","The picked edge changed; pick it again.");

    private static SheetEdge SheetEdgeAt(SheetEdgeSet sheet,int index)
    {
        if(sheet.Edges.FirstOrDefault(e=>e.Index==index) is {} edge)return edge;
        if(sheet.Other.TryGetValue(index,out double other))
            throw CadMessage.Failure("Kernel.EdgeFlangeNotUniformSheet",
                $"The sheet is {Text(other)} mm thick at this edge and {Text(sheet.Thickness)} mm elsewhere; an edge flange needs a sheet of one thickness.",
                Text(other),Text(sheet.Thickness));
        throw CadMessage.Failure("Kernel.EdgeFlangeNotSheetEdge","Pick a straight edge where a face of the sheet meets a side face of its thickness.");
    }
    private static string Text(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);

    /// <summary>
    /// The edges of a one-solid body flanges can stand on. The thickness is the distance from the largest planar face to the nearest planar
    /// face that faces it (as Unfold measures it); an edge qualifies when it is a straight line between two perpendicular planar faces, one
    /// of which (the side face) lies wholly within that thickness behind the other (the face of the sheet).
    /// </summary>
    private static SheetEdgeSet ReadSheetEdges(Shape body,CancellationToken token)
    {
        if(NativeBrep.CountUnique(body,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
            throw CadMessage.Failure("Kernel.EdgeFlangeNeedsOneSolid","An edge flange is put on one solid sheet-metal body.");
        using var map=TopologySnapshot.Create(body);
        using var members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();global::OCCT.TopExp.MapShapes(body,members);
        if(members.Extent()!=map.Topology.Count)throw CadMessage.Failure("Kernel.EdgeFlangeTopologyUnreadable","The body's topology could not be read consistently.");
        using var adjacency=body.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        int count=adjacency.Ancestors.Count;
        if(count>4096)throw CadMessage.Failure("Kernel.EdgeFlangeTooManyFaces","Edge flanges are put on bodies of at most 4096 faces.");
        var planar=new bool[count];var points=new Vector3d[count];var normals=new Vector3d[count];var areas=new double[count];
        for(int f=0;f<count;f++)
        {
            token.ThrowIfCancellationRequested();var shape=adjacency.Ancestors[f];
            using var face=global::OCCT.TopoDSFunctions.Face(shape);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
            var type=surface.GetType();
            if(type is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere or
                global::OCCT.GeomAbs_SurfaceType.GeomAbs_Torus or global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfRevolution)continue;
            var center=SurfaceModeling.Evaluate(shape,new(0.5,0.5),normalized:true);
            if(center.Normal is not {} n)continue;
            if(type!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane&&!Flat(shape,V(center.Point),V(n).Normalized()))continue;
            planar[f]=true;points[f]=V(center.Point);normals[f]=V(n).Normalized();areas[f]=FaceArea(shape);
        }
        // The thickness, as Unfold measures it from the largest planar face.
        var largest=Enumerable.Range(0,count).Where(f=>planar[f]).OrderByDescending(f=>areas[f]).ThenBy(f=>f).FirstOrDefault(-1);
        double thickness=double.PositiveInfinity;
        if(largest>=0)for(int f=0;f<count;f++)
        {
            if(!planar[f]||normals[f].Dot(normals[largest])>-1+1e-6)continue;
            double d=(points[largest]-points[f]).Dot(normals[largest]);
            if(d<=1e-6||d>=thickness)continue;
            using var query=new global::OCCT.BRepExtrema_DistShapeShape(adjacency.Ancestors[largest],adjacency.Ancestors[f]);
            if(query.IsDone()&&query.NbSolution()>0&&Math.Abs(query.Value()-d)<=1e-6*Math.Max(1,d))thickness=d;
        }
        if(!double.IsFinite(thickness))
            throw CadMessage.Failure("Kernel.EdgeFlangeNotSheetMetal","The body is not a sheet of one thickness: no face lies opposite its largest face.");
        var vertices=new Dictionary<int,Vector3d[]>();
        Vector3d[] Corners(int f)
        {
            if(vertices.TryGetValue(f,out var known))return known;
            var shapes=adjacency.Ancestors[f].GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
            try
            {
                var result=shapes.Select(v=>{using var vertex=global::OCCT.TopoDSFunctions.Vertex(v);using var p=global::OCCT.BRep_Tool.Pnt(vertex);return new Vector3d(p.X(),p.Y(),p.Z());}).ToArray();
                vertices[f]=result;return result;
            }
            finally{foreach(var v in shapes)v.Dispose();}
        }
        var edges=new List<SheetEdge>();var other=new Dictionary<int,double>();
        for(int i=0;i<adjacency.Items.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            var owners=adjacency.GetAncestorIndices(i);
            if(owners.Length!=2||owners.Span[0]==owners.Span[1])continue;
            int f1=owners.Span[0],f2=owners.Span[1];
            if(!planar[f1]||!planar[f2]||Math.Abs(normals[f1].Dot(normals[f2]))>1e-7)continue;
            using var native=global::OCCT.TopoDSFunctions.Edge(adjacency.Items[i]);
            if(global::OCCT.BRep_Tool.Degenerated(native))continue;
            Vector3d a,b;
            using(var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(native))
            {
                var kind=curve.GetType();
                if(kind is global::OCCT.GeomAbs_CurveType.GeomAbs_Circle or global::OCCT.GeomAbs_CurveType.GeomAbs_Ellipse or global::OCCT.GeomAbs_CurveType.GeomAbs_Hyperbola or
                    global::OCCT.GeomAbs_CurveType.GeomAbs_Parabola)continue;
                double first=curve.FirstParameter(),last=curve.LastParameter();
                using(var p=curve.Value(first))a=V(p);
                using(var q=curve.Value(last))b=V(q);
                // A spline edge counts when it is straight: every sample lies on the chord.
                if(kind!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line&&(b-a).Length>1e-6&&!Enumerable.Range(1,15).All(k=>
                {
                    using var m=curve.Value(first+(last-first)*k/16);var d=V(m)-a;var chord=(b-a).Normalized();return(d-chord*d.Dot(chord)).Length<=1e-7;
                }))continue;
            }
            if((b-a).Length<=1e-6)continue;
            // The side face lies within [−extent, 0] along the sheet face's normal, from the edge.
            double? Extent(int sheetFace,int side)
            {
                var n=normals[sheetFace];double min=0,max=0;
                foreach(var p in Corners(side)){double h=(p-a).Dot(n);min=Math.Min(min,h);max=Math.Max(max,h);}
                return max<=1e-6&&min< -1e-6?-min:null;
            }
            var e1=Extent(f1,f2);var e2=Extent(f2,f1);
            bool fits1=e1 is {} x1&&Math.Abs(x1-thickness)<=1e-6,fits2=e2 is {} x2&&Math.Abs(x2-thickness)<=1e-6;
            int index=members.FindIndex(native)-1;
            if(index<0)continue;
            if(!fits1&&!fits2)
            {
                if(e1 is {} o1&&(e2 is null||areas[f1]>=areas[f2]))other[index]=o1;else if(e2 is {} o2)other[index]=o2;
                continue;
            }
            int sheetFace=fits1&&(!fits2||areas[f1]>=areas[f2])?f1:f2;int sideFace=sheetFace==f1?f2:f1;
            var u=normals[sheetFace].Cross(normals[sideFace]);
            var along=(b-a).Normalized();
            if(Math.Abs(Math.Abs(along.Dot(u))-1)>1e-7)continue;
            if(along.Dot(u)<0)(a,b)=(b,a);
            edges.Add(new(index,a,b,normals[sheetFace]));
        }
        return new(thickness,map.Fingerprint,edges,other);
    }

    private GeometryResult EvaluateSheetMetalEdgeFlange(SheetMetalEdgeFlangeRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        var sheet=ReadSheetEdges(source,token);
        double t=sheet.Thickness,r=recipe.BendRadius,angle=recipe.AngleRadians,s=recipe.BendStart(t),wall=recipe.Wall(t);
        var picked=new SheetEdge[recipe.Edges.Length];
        for(int i=0;i<picked.Length;i++)
        {
            var stored=recipe.Edges[i];
            if(stored.Edge.Fingerprint!=sheet.Fingerprint)throw PickedEdgeChanged();
            var edge=SheetEdgeAt(sheet,stored.Edge.FullTopologyIndex);
            if((edge.Start-stored.Start).Length>1e-6||(edge.End-stored.End).Length>1e-6||edge.Normal.Dot(stored.Normal)<1-1e-9)throw PickedEdgeChanged();
            picked[i]=edge;
        }
        if(wall<=1e-6)
        {
            double least=recipe.Length-wall;
            throw CadMessage.Failure("Kernel.EdgeFlangeShorterThanBend",$"The flange must be longer than {Text(least)} mm to reach past its bend.",Text(least));
        }
        // Corners: an edge ending where another starts on the same face, turning toward the material's side.
        int n=picked.Length;var startCorner=new double?[n];var endCorner=new double?[n];
        var mitres=new List<(int A,int B,Vector3d Point,Vector3d Normal,double Run)>();
        double span0=picked.Max(e=>e.Length);
        if(recipe.StartOffset==0&&recipe.EndOffset==0)
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)
            {
                if(i==j)continue;var a=picked[i];var b=picked[j];
                if(a.Normal.Dot(b.Normal)<1-1e-9||Math.Abs((b.Start-a.Start).Dot(a.Normal))>1e-6||(a.End-b.Start).Length>1e-6)continue;
                double cross=a.Direction.Cross(b.Direction).Dot(a.Normal),dot=a.Direction.Dot(b.Direction);
                if(cross<=1e-9)continue;
                if(endCorner[i] is not null||startCorner[j] is not null)
                    throw CadMessage.Failure("Kernel.EdgeFlangeCornerAmbiguous","More than two flanges of the feature meet at one corner.");
                double interior=Math.PI-Math.Atan2(cross,dot);
                if(interior<Math.PI/180)throw CadMessage.Failure("Kernel.EdgeFlangeCornerTooSharp","Two flanges meet at a corner sharper than 1°; they cannot be mitred.");
                double back=s/Math.Tan(interior/2);
                endCorner[i]=back;startCorner[j]=back;
                double reach=s+r+t+wall;
                mitres.Add((i,j,a.End,(a.Direction+b.Direction).Normalized(),reach/Math.Tan(interior/2)+reach+1));
            }
        double size=2*(span0+s+r+2*t+wall+mitres.Select(m=>m.Run).DefaultIfEmpty(0).Max())+10;
        var trims=new List<Shape>();var reliefs=new List<Shape>();var pieces=new List<Shape>();var probes=new List<Shape>();
        var frames=new RigidTransform3d[n];var spans=new (double From,double To,bool LowCorner,bool HighCorner)[n];
        var bodies=new List<Shape>();
        Shape? result=null;
        try
        {
            // Frames and spans: x from the low end, the sheet at z ∈ [0, T], the flange rising toward +z.
            for(int i=0;i<n;i++)
            {
                var e=picked[i];var inward=e.Normal.Cross(e.Direction);
                frames[i]=recipe.Flip?new RigidTransform3d(e.End,FromBasis(e.Direction*-1,inward,e.Normal*-1))
                    :new RigidTransform3d(e.Start-e.Normal*t,FromBasis(e.Direction,inward,e.Normal));
                double lowOffset=recipe.Flip?recipe.EndOffset:recipe.StartOffset,highOffset=recipe.Flip?recipe.StartOffset:recipe.EndOffset;
                double? low=recipe.Flip?endCorner[i]:startCorner[i],high=recipe.Flip?startCorner[i]:endCorner[i];
                double from=low??lowOffset,to=e.Length-(high??highOffset);
                if(to-from<=1e-6)
                    throw CadMessage.Failure("Kernel.EdgeFlangeTooShortForCorner",$"Edge {i+1} is too short for its flange once the corners are mitred.",i+1);
                spans[i]=(from,to,low is not null,high is not null);
                if(s>1e-9)trims.Add(MovedInto(SheetBlock(lowOffset,0,0,e.Length-lowOffset-highOffset,s,t),frames[i]));
            }
            Shape trimmed;
            if(trims.Count>0)
            {
                using var union=FuseAll(trims,token);double volume=union.InspectVolumeProperties().Mass;
                using(var common=source.Common(union))
                {
                    double there=common.InspectVolumeProperties().Mass;
                    if(Math.Abs(there-volume)>Math.Max(1e-6,volume*1e-6))
                        throw CadMessage.Failure("Kernel.EdgeFlangeNoRoomForBend",
                            $"The bend needs {Text(s)} mm of flat sheet behind each edge; put the bend outside or pick other edges.",Text(s));
                }
                trimmed=source.Cut(union);
            }
            else trimmed=source.Clone();
            bodies.Add(trimmed);
            // Reliefs beside bend ends where the trimmed sheet goes on.
            double w=recipe.ReliefWidth,d=recipe.ReliefDepth;
            if(s>1e-9)for(int i=0;i<n;i++)
            {
                var (from,to,lowCorner,highCorner)=spans[i];
                foreach(var (x,side,corner) in new[]{(from,-1,lowCorner),(to,1,highCorner)})
                {
                    if(corner)continue;
                    double probe=Math.Min(w,1e-2);
                    using(var slab=MovedInto(SheetBlock(side<0?x-probe:x,0,0,probe,s,t),frames[i]))using(var beside=trimmed.Common(slab))
                        if(beside.InspectVolumeProperties().Mass<=1e-9)continue;
                    double left=side<0?x-w:x;
                    if(recipe.Relief==EdgeFlangeRelief.Obround)
                    {
                        double straight=s+d-w/2;
                        if(straight< -1e-9)throw CadMessage.Failure("Kernel.EdgeFlangeObroundReliefTooShort",
                            $"An obround relief {Text(w)} mm wide needs a depth of at least {Text(Math.Max(0,w/2-s))} mm here.",Text(w),Text(Math.Max(0,w/2-s)));
                        if(straight>1e-9)reliefs.Add(MovedInto(SheetBlock(left,0,0,w,straight,t),frames[i]));
                        using var maker=new global::OCCT.BRepPrimAPI_MakeCylinder(w/2,t);var cylinder=maker.Shape();
                        reliefs.Add(MovedInto(MovedInto(cylinder,RigidTransform3d.Translate(left+w/2,Math.Max(0,straight),0)),frames[i]));
                    }
                    else reliefs.Add(MovedInto(SheetBlock(left,0,0,w,s+d,t),frames[i]));
                }
            }
            var body=trimmed;
            if(reliefs.Count>0)
            {
                using var union=FuseAll(reliefs,token);body=trimmed.Cut(union);bodies.Add(body);
                if(NativeBrep.CountUnique(body,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
                    throw CadMessage.Failure("Kernel.EdgeFlangeReliefSplitsBody","A relief would cut the body apart; make the reliefs smaller or move the flange.");
            }
            double expected=body.InspectVolumeProperties().Mass;
            var bendTransform=RigidTransform3d.Translate(0,s,t+r)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new Vector3d(1,0,0),-angle))*
                RigidTransform3d.Translate(0,-s,-(t+r));
            Shape Mitred(Shape wallPiece,int i)
            {
                foreach(var m in mitres)
                {
                    if(m.A!=i&&m.B!=i)continue;
                    var keep=m.A==i?m.Normal:m.Normal*-1;
                    using var half=HalfSpaceBlock(m.Point-keep*(recipe.MitreGap/2),keep,size);
                    var clipped=wallPiece.Common(half);wallPiece.Dispose();wallPiece=clipped;
                }
                return wallPiece;
            }
            for(int i=0;i<n;i++)
            {
                token.ThrowIfCancellationRequested();
                var (from,to,lowCorner,highCorner)=spans[i];double span=to-from;
                double runLow=lowCorner?mitres.First(m=>m.B==i&&!recipe.Flip||m.A==i&&recipe.Flip).Run:0,
                    runHigh=highCorner?mitres.First(m=>m.A==i&&!recipe.Flip||m.B==i&&recipe.Flip).Run:0;
                pieces.Add(MovedInto(MovedInto(SheetBend(span,t,t+r,-angle),RigidTransform3d.Translate(from,s,0)),frames[i]));
                expected+=span*angle*((r+t)*(r+t)-r*r)/2;
                var wallPiece=MovedInto(MovedInto(SheetBlock(from-runLow,s-wall,0,span+runLow+runHigh,wall,t),bendTransform),frames[i]);
                if(lowCorner||highCorner)
                {
                    wallPiece=Mitred(wallPiece,i);
                    if(NativeBrep.CountUnique(wallPiece,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1){wallPiece.Dispose();throw MitreFails();}
                    expected+=wallPiece.InspectVolumeProperties().Mass;
                }
                else expected+=wall*t*span;
                pieces.Add(wallPiece);
                // The contact probe runs past the free ends of the bend and wall, where nothing of the body may be.
                double eLow=lowCorner?0:FlangeContactProbe,eHigh=highCorner?0:FlangeContactProbe;
                probes.Add(MovedInto(MovedInto(SheetBend(span+eLow+eHigh,t,t+r,-angle),RigidTransform3d.Translate(from-eLow,s,0)),frames[i]));
                var probeWall=MovedInto(MovedInto(SheetBlock(from-runLow-eLow,s-wall,0,span+runLow+runHigh+eLow+eHigh,wall,t),bendTransform),frames[i]);
                probes.Add(lowCorner||highCorner?Mitred(probeWall,i):probeWall);
            }
            double bodyVolume=body.InspectVolumeProperties().Mass;
            foreach(var probe in probes)
            {
                using var touching=body.Common(probe);double touched=touching.InspectVolumeProperties().Mass;
                if(touched>1e-7+1e-9*bodyVolume)
                    throw CadMessage.Failure("Kernel.EdgeFlangeCollides",
                        $"A flange runs into the body beside it ({Text(touched)} mm³); add offsets or reliefs, or shorten it.",Text(touched));
            }
            // The flanges go first, so that where a bend meets the sheet along a straight edge that the body carries as a spline (a cut-out
            // edge, say), the edge they share is the bend's line, which Unfold follows.
            using(var flanges=FuseAll(pieces,token))result=flanges.Fuse(body);
            using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(result,true,true))
            {
                unify.Build();var unified=unify.Shape();
                if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
            }
            double actual=result.InspectVolumeProperties().Mass;
            if(Math.Abs(actual-expected)>Math.Max(1e-6,expected*1e-6))
                throw CadMessage.Failure("Kernel.EdgeFlangeOverlaps",
                    $"The flanges overlap each other or the body (volume {Text(actual)} vs {Text(expected)} mm³); add offsets or reliefs, or shorten them.",Text(actual),Text(expected));
            if(NativeBrep.CountUnique(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1||!NativeBrep.IsValid(result))
                throw CadMessage.Failure("Kernel.EdgeFlangeNotOneSolid","The edge flange did not give one valid solid.");
            using var stored=OcctGeometryBridge.StoreShape(result,assets);
            if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.EdgeFlangeNotOneSolid","The edge flange did not give one valid solid.");
            double allowance=recipe.Allowance(t);
            var summary=string.Join("; ",picked.Select((e,i)=>
                $"#{i+1}: {recipe.AngleDegrees:0.###}°, R {r:0.###}, T {t:0.###}, BA {allowance:0.###}, wall {wall:0.###} over {spans[i].To-spans[i].From:0.###}"));
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                [new("SHEETMETAL.BENDS",summary),
                 new("HISTORY.UNSUPPORTED","Sheet metal topology history is not composed; reselect final topology explicitly.")]);
        }
        finally
        {
            result?.Dispose();
            foreach(var shape in trims.Concat(reliefs).Concat(pieces).Concat(probes).Concat(bodies))shape.Dispose();
        }
    }

    private static CadValidationException MitreFails()=>
        CadMessage.Failure("Kernel.EdgeFlangeMitreFails","The flanges meeting at a corner could not be mitred; change the angle, length or gap.");

    /// <summary><paramref name="local"/> moved into <paramref name="frame"/>; the local shape is disposed.</summary>
    private static Shape MovedInto(Shape local,RigidTransform3d frame)
    {
        using(local){using var native=OcctGeometryBridge.ToNative(frame);return local.Transformed(native);}
    }

    /// <summary>A block of side <paramref name="size"/> holding the half-space (X − point)·normal ≤ 0 near <paramref name="point"/>.</summary>
    private static Shape HalfSpaceBlock(Vector3d point,Vector3d normal,double size)
    {
        var z=normal*-1;var helper=Math.Abs(z.X)<0.9?new Vector3d(1,0,0):new Vector3d(0,1,0);
        var x=helper.Cross(z).Normalized();var y=z.Cross(x);
        return MovedInto(SheetBlock(-size/2,-size/2,0,size,size,size),new RigidTransform3d(point,FromBasis(x,y,z)));
    }

    private static Shape FuseAll(List<Shape> shapes,CancellationToken token)
    {
        var result=shapes[0].Clone();
        foreach(var shape in shapes.Skip(1))
        {
            token.ThrowIfCancellationRequested();
            var fused=result.Fuse(shape);result.Dispose();result=fused;
        }
        return result;
    }
}
