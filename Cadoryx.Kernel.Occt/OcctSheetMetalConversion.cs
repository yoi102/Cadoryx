using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// A solid converted to sheet metal (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), as SOLIDWORKS' Convert to Sheet Metal does
/// it for planar faces and straight edges. The walls are the fixed face and the planar faces reached from it across the bend edges, which
/// must form a tree. Every wall becomes a right prism of thickness T on its face (inside the solid, or outside it when the thickness is
/// reversed) whose outline is the face's outline with each side moved square to itself: back by the setback at a bend, R·tan(θ/2) from
/// the bend's inner surface, (R+T)·tan(θ/2) from its outer; at a rip one wall runs to the corner and the other stops the rip gap clear of
/// it; an open side stays where it is. Each bend is the plate end's cross-section revolved by θ about the bend axis, so bends and walls
/// are exact and tangent and the sheet develops with BA = θ(R + K·T). Where a wall runs on past the end of its bend a relief is cut, d =
/// ratio·T wide and d deep past the bend region (rectangular, or with a round end), or none (tear). The parts must not overlap: their
/// volumes must add up to the volume of the result, as for flanges.
/// </summary>
public sealed partial class OcctGeometryKernel : ISheetMetalConversionKernel
{
    private const double ConvertAngleTolerance=1e-9;

    private sealed class ConversionModel:IDisposable
    {
        internal required Shape Source {get;init;}
        internal required TopologySnapshot Map {get;init;}
        internal required TopologyAdjacency Adjacency {get;init;}
        internal required global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher Members {get;init;}
        internal required ConversionFace[] Faces {get;init;}
        internal required ConversionEdge[] Edges {get;init;}
        internal required Dictionary<int,int> FaceOf {get;init;}
        internal required Dictionary<int,int> EdgeOf {get;init;}
        internal int Index(Shape shape)=>Members.FindIndex(shape)-1;
        public void Dispose(){Members.Dispose();Adjacency.Dispose();Map.Dispose();Source.Dispose();}
    }
    /// <summary>A face of the solid: its topology index and, when planar, its outward normal, a point, its area and centre.</summary>
    private sealed record ConversionFace(int Index,bool Planar,Vector3d Normal,Vector3d Point,double Area,Vector3d Center);
    /// <summary>An edge of the solid: its topology index, the faces it joins (in <see cref="ConversionModel.Faces"/>), whether it is a straight line and its ends.</summary>
    private sealed record ConversionEdge(int Index,int[] Faces,bool Straight,Vector3d Start,Vector3d End);
    /// <summary>A side of a wall's outline: the edge, its oriented ends and the unit direction in the wall's plane square to it, into the wall.</summary>
    private sealed record WallSide(int Edge,Vector3d Start,Vector3d End,Vector3d Inward);
    private sealed class Wall
    {
        internal required int Face {get;init;}
        internal required int Order {get;init;}
        internal required WallSide[] Sides {get;init;}
        internal required List<Shape> Holes {get;init;}
        /// <summary>How far each side moves into the wall (negative: out of it).</summary>
        internal double[] Offsets=[];
        /// <summary>The moved sides, from their start to their end.</summary>
        internal (Vector3d Start,Vector3d End)[] Moved=[];
        internal List<Vector3d> Outline=[];
    }
    private enum SideKind { Open, Bend, Rip, Seam }
    private sealed class ConversionPlan:IDisposable
    {
        internal required List<Wall> Walls {get;init;}
        internal required List<int> Bends {get;init;}
        internal required List<int> Rips {get;init;}
        public void Dispose(){foreach(var wall in Walls)foreach(var hole in wall.Holes)hole.Dispose();}
    }

    public Task<SheetMetalConversionPick> ReadConversionPickAsync(DocumentSnapshot document,BodyId bodyId,int fullTopologyIndex,string fingerprint,
        IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();
        if(!document.Bodies.TryGetValue(bodyId,out var body)||body.Producer is not {} producer||!document.Features.TryGetValue(producer,out var feature)||
           feature.IsStale||feature.IsSuppressed||feature.Result!=body.Geometry)
            throw CadMessage.Failure("Kernel.ConvertNeedsFeatureBody","Only a body made by a current feature can be converted (an imported body without its feature, or one out of date, cannot be followed).");
        using var hold=assets.Acquire(feature.Result.AssetId);
        using var model=ReadConversionModel(feature.Result,assets,token);
        if(model.Map.Fingerprint!=fingerprint||fullTopologyIndex<0||fullTopologyIndex>=model.Map.Topology.Count)
            throw CadMessage.Failure("Kernel.AssemblyBRepMapChanged","The picked BRep map changed; reselect the face or edge.");
        ExactTopologySelection Selection(HistoryShapeKind kind)=>new(document.Id,producer,feature.Result.Revision,feature.Result.AssetId,model.Map.Fingerprint,fullTopologyIndex,kind,HistoryAdapterVersion);
        if(model.FaceOf.TryGetValue(fullTopologyIndex,out int f))
        {
            var face=model.Faces[f];
            if(!face.Planar)throw CadMessage.Failure("Kernel.ConvertFixedFaceNotPlanar","The fixed face must be planar.");
            return new SheetMetalConversionPick(feature.Result,producer,new(Selection(HistoryShapeKind.Face),face.Center,face.Normal),null);
        }
        if(model.EdgeOf.TryGetValue(fullTopologyIndex,out int e))
            return new SheetMetalConversionPick(feature.Result,producer,null,BendAnchor(model,e,Selection(HistoryShapeKind.Edge)));
        throw CadMessage.Failure("Kernel.ConvertPickFaceOrEdge","Pick a planar face or a straight edge of the solid.");
    },token);

    public Task<SheetMetalConversionLayout> LayOutConversionAsync(SheetMetalConversionRecipe recipe,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        recipe.Validate();
        using var model=ReadConversionModel(recipe.Source,assets,token);
        using var plan=PlanConversion(model,recipe,token);
        SheetMetalConversionLine Line(int e)=>new(model.Edges[e].Index,model.Edges[e].Start,model.Edges[e].End);
        var fixedWall=plan.Walls[0];
        return new SheetMetalConversionLayout(plan.Walls.Count,[..plan.Bends.Select(Line)],[..plan.Rips.Select(Line)],
            [..fixedWall.Sides.Select(s=>new SheetMetalConversionLine(model.Edges[s.Edge].Index,s.Start,s.End))]);
    },token);

    public Task<SheetMetalConversionRecipe> FollowConversionAsync(SheetMetalConversionRecipe recipe,DocumentSnapshot document,FeatureId source,IAssetStore assets,
        CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();
        if(!document.Features.TryGetValue(source,out var feature)||feature.IsStale||feature.IsSuppressed)
            throw CadMessage.Failure("Kernel.ConvertSourceGone","The solid the sheet metal was converted from is not current.");
        var geometry=feature.Result;
        if(geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.ConvertNeedsOneSolid","Only one valid solid can be converted to sheet metal.");
        using var hold=assets.Acquire(geometry.AssetId);
        using var model=ReadConversionModel(geometry,assets,token);
        ExactTopologySelection Selection(int index,HistoryShapeKind kind)=>new(document.Id,source,geometry.Revision,geometry.AssetId,model.Map.Fingerprint,index,kind,HistoryAdapterVersion);
        // The fixed face: a planar face facing the same way, on the plane it was on (else the nearest such plane), the nearest to where its centre was.
        var old=recipe.FixedFace;
        var faces=Enumerable.Range(0,model.Faces.Length).Where(i=>model.Faces[i].Planar&&model.Faces[i].Normal.Dot(old.Normal)>1-1e-9).ToArray();
        double Plane(int i)=>Math.Abs((model.Faces[i].Point-old.Point).Dot(old.Normal));
        double size=Math.Max(1,model.Faces.Where(x=>x.Planar).Max(x=>Math.Sqrt(x.Area)));
        double tolerance=1e-7*size;
        if(faces.Length==0)throw CadMessage.Failure("Kernel.ConvertFixedFaceLost","The fixed face is gone from the solid; edit the conversion and pick it again.");
        double nearestPlane=faces.Min(Plane);
        var onPlane=faces.Where(i=>Plane(i)<=nearestPlane+tolerance).OrderBy(i=>(model.Faces[i].Center-old.Point).Length).ToArray();
        if(onPlane.Length>1&&(model.Faces[onPlane[1]].Center-old.Point).Length-(model.Faces[onPlane[0]].Center-old.Point).Length<=tolerance)
            throw CadMessage.Failure("Kernel.ConvertFixedFaceAmbiguous","The fixed face can no longer be told apart from another face; edit the conversion and pick it again.");
        var fixedFace=model.Faces[onPlane[0]];
        var bends=ImmutableArray.CreateBuilder<SheetMetalConversionBend>();
        foreach(var bend in recipe.Bends)
        {
            token.ThrowIfCancellationRequested();
            // A bend edge: a straight edge along the same direction between two planar faces facing the ways its faces faced, the nearest to its old line.
            var along=(bend.End-bend.Start).Normalized();
            bool Matches(int e)
            {
                var edge=model.Edges[e];
                if(!edge.Straight||edge.Faces.Length!=2||!model.Faces[edge.Faces[0]].Planar||!model.Faces[edge.Faces[1]].Planar)return false;
                var direction=(edge.End-edge.Start).Normalized();if(Math.Abs(direction.Dot(along))<1-1e-9)return false;
                var a=model.Faces[edge.Faces[0]].Normal;var b=model.Faces[edge.Faces[1]].Normal;
                return a.Dot(bend.FirstNormal)>1-1e-9&&b.Dot(bend.SecondNormal)>1-1e-9||a.Dot(bend.SecondNormal)>1-1e-9&&b.Dot(bend.FirstNormal)>1-1e-9;
            }
            double Distance(int e)
            {
                var edge=model.Edges[e];var middle=(bend.Start+bend.End)*.5;var direction=(edge.End-edge.Start).Normalized();
                var offset=middle-edge.Start;return (offset-direction*offset.Dot(direction)).Length;
            }
            var candidates=Enumerable.Range(0,model.Edges.Length).Where(Matches).OrderBy(Distance).ToArray();
            if(candidates.Length==0)
                throw CadMessage.Failure("Kernel.ConvertBendEdgeLost","A bend edge is gone from the solid; edit the conversion and pick its edges again.");
            if(candidates.Length>1&&Distance(candidates[1])-Distance(candidates[0])<=tolerance)
                throw CadMessage.Failure("Kernel.ConvertBendEdgeAmbiguous","A bend edge can no longer be told apart from another edge; edit the conversion and pick its edges again.");
            bends.Add(BendAnchor(model,candidates[0],Selection(model.Edges[candidates[0]].Index,HistoryShapeKind.Edge)));
        }
        var followed=recipe with
        {
            Source=geometry,FixedFace=new(Selection(fixedFace.Index,HistoryShapeKind.Face),fixedFace.Center,fixedFace.Normal),Bends=bends.ToImmutable()
        };
        followed.Validate();
        return followed;
    },token);

    private static SheetMetalConversionBend BendAnchor(ConversionModel model,int e,ExactTopologySelection selection)
    {
        var edge=model.Edges[e];
        if(!edge.Straight||edge.Faces.Length!=2||!model.Faces[edge.Faces[0]].Planar||!model.Faces[edge.Faces[1]].Planar)
            throw CadMessage.Failure("Kernel.ConvertBendEdgeNotStraight","A bend edge must be a straight edge between two planar faces.");
        return new(selection,edge.Start,edge.End,model.Faces[edge.Faces[0]].Normal,model.Faces[edge.Faces[1]].Normal);
    }

    private GeometryResult EvaluateSheetMetalConversion(SheetMetalConversionRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var model=ReadConversionModel(recipe.Source,assets,token);
        using var plan=PlanConversion(model,recipe,token);
        using var converted=ConvertedShape(model,plan,recipe,token,out var summary);
        token.ThrowIfCancellationRequested();
        using var stored=OcctGeometryBridge.StoreShape(converted,assets);
        if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.ConvertNotOneSolid","The converted sheet metal is not one solid.");
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("SHEETMETAL.CONVERT",summary),new("HISTORY.UNSUPPORTED","Sheet metal topology history is not composed; reselect final topology explicitly.")]);
    }

    /// <summary>The solid's faces and edges, with the exact topology map the picks were made on.</summary>
    private static ConversionModel ReadConversionModel(GeometryAssetRef geometry,IAssetStore assets,CancellationToken token)
    {
        var shape=OcctGeometryBridge.ReadShape(geometry,assets);
        TopologySnapshot? map=null;TopologyAdjacency? adjacency=null;global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher? members=null;
        try
        {
            token.ThrowIfCancellationRequested();
            if(Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1||!shape.GetValidationReport(true,true).IsValid)
                throw CadMessage.Failure("Kernel.ConvertNeedsOneSolid","Only one valid solid can be converted to sheet metal.");
            map=TopologySnapshot.Create(shape);
            members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();global::OCCT.TopExp.MapShapes(shape,members);
            adjacency=shape.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            if(adjacency.Ancestors.Count>4096)throw CadMessage.Failure("Kernel.ConvertTooManyFaces","Converting to sheet metal supports solids of at most 4096 faces.");
            var faces=new ConversionFace[adjacency.Ancestors.Count];var faceOf=new Dictionary<int,int>();
            for(int f=0;f<faces.Length;f++)
            {
                token.ThrowIfCancellationRequested();
                var face=adjacency.Ancestors[f];int index=members.FindIndex(face)-1;
                var normal=ConversionPlaneNormal(face);bool planar=normal is not null;
                var area=face.InspectProperties(MassPropertyKind.Area);var center=new Vector3d(area.CenterOfMass.X,area.CenterOfMass.Y,area.CenterOfMass.Z);
                faces[f]=new(index,planar,normal??Vector3d.Zero,center,area.Mass,center);faceOf[index]=f;
            }
            var edges=new ConversionEdge[adjacency.Items.Count];var edgeOf=new Dictionary<int,int>();
            for(int e=0;e<edges.Length;e++)
            {
                var edge=adjacency.Items[e];int index=members.FindIndex(edge)-1;
                using var native=global::OCCT.TopoDSFunctions.Edge(edge);
                bool degenerated=global::OCCT.BRep_Tool.Degenerated(native);
                var curve=edge.GetEdgeCurveSnapshot();
                var start=new Vector3d(curve.StartPoint.X,curve.StartPoint.Y,curve.StartPoint.Z);var end=new Vector3d(curve.EndPoint.X,curve.EndPoint.Y,curve.EndPoint.Z);
                bool straight=!degenerated&&curve.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line&&(end-start).Length>1e-9;
                var owners=adjacency.GetAncestorIndices(e).ToArray().Distinct().ToArray();
                edges[e]=new(index,owners,straight,start,end);edgeOf[index]=e;
            }
            return new ConversionModel{Source=shape,Map=map,Adjacency=adjacency,Members=members,Faces=faces,Edges=edges,FaceOf=faceOf,EdgeOf=edgeOf};
        }
        catch{members?.Dispose();adjacency?.Dispose();map?.Dispose();shape.Dispose();throw;}
    }

    /// <summary>
    /// The outward normal of a face that is exactly planar: a plane, or a surface of linear extrusion (an extruded straight side) whose
    /// basis and generator are both lines, as the planar size inspector proves it; null for any other face.
    /// </summary>
    private static Vector3d? ConversionPlaneNormal(Shape face)
    {
        var surface=face.GetFaceSurfaceSnapshot();
        if(surface.SurfaceType is not (global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane or global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion)||
           !double.IsFinite(surface.FirstUParameter)||!double.IsFinite(surface.LastUParameter)||!double.IsFinite(surface.FirstVParameter)||!double.IsFinite(surface.LastVParameter)||
           surface.LastUParameter<=surface.FirstUParameter||surface.LastVParameter<=surface.FirstVParameter)return null;
        double u=(surface.FirstUParameter+surface.LastUParameter)/2,v=(surface.FirstVParameter+surface.LastVParameter)/2;
        if(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion)
            try
            {
                using var basis=SurfaceModeling.CreateIsoEdge(face,SurfaceIsoDirection.ConstantV,v,new(surface.FirstUParameter,surface.LastUParameter));
                using var generator=SurfaceModeling.CreateIsoEdge(face,SurfaceIsoDirection.ConstantU,u,new(surface.FirstVParameter,surface.LastVParameter));
                if(basis.GetEdgeCurveSnapshot().CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line||generator.GetEdgeCurveSnapshot().CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line)return null;
            }
            // An iso-curve OCCT cannot build or read proves nothing; the face is then taken as not planar.
            catch(Exception e) when(e is ArgumentException or InvalidOperationException&&e is not CadValidationException){return null;}
        // EvaluateFace applies the face orientation, so this is the solid's outward normal.
        var at=face.EvaluateFace(u,v);var normal=new Vector3d(at.Normal.X,at.Normal.Y,at.Normal.Z);
        return double.IsFinite(normal.Length)&&normal.Length>.5?normal.Normalized():null;
    }

    /// <summary>Checks the picks against the solid's map and works out the walls, bends and rips and every wall's outline.</summary>
    private static ConversionPlan PlanConversion(ConversionModel model,SheetMetalConversionRecipe recipe,CancellationToken token)
    {
        foreach(var selection in recipe.Selections)
            if(!IsTopologySelectionAdapter(selection.AdapterVersion)||selection.Fingerprint!=model.Map.Fingerprint||selection.FullTopologyIndex>=model.Map.Topology.Count||
               !(selection.Kind==HistoryShapeKind.Face?model.FaceOf.ContainsKey(selection.FullTopologyIndex):model.EdgeOf.ContainsKey(selection.FullTopologyIndex)))
                throw CadMessage.Failure("Kernel.ConvertPicksDiffer","The picked faces and edges differ from the solid; edit the conversion and pick them again.");
        int fixedFace=model.FaceOf[recipe.FixedFace.Face.FullTopologyIndex];
        if(!model.Faces[fixedFace].Planar)throw CadMessage.Failure("Kernel.ConvertFixedFaceNotPlanar","The fixed face must be planar.");
        var bendEdges=recipe.Bends.Select(b=>model.EdgeOf[b.Edge.FullTopologyIndex]).ToList();
        foreach(int e in bendEdges)
        {
            var edge=model.Edges[e];
            if(!edge.Straight||edge.Faces.Length!=2)throw CadMessage.Failure("Kernel.ConvertBendEdgeNotStraight","A bend edge must be a straight edge between two planar faces.");
        }
        // The walls: the fixed face and every face reached from it across a bend edge; the bends must form a tree.
        var walls=new List<int>{fixedFace};var tree=new List<int>();
        for(bool grew=true;grew;)
        {
            grew=false;
            foreach(int e in bendEdges.Where(e=>!tree.Contains(e)))
            {
                var pair=model.Edges[e].Faces;bool first=walls.Contains(pair[0]),second=walls.Contains(pair[1]);
                if(first==second)continue;
                int next=first?pair[1]:pair[0];
                if(!model.Faces[next].Planar)throw CadMessage.Failure("Kernel.ConvertWallCurved","A wall would be a curved face: only planar faces can be walls; leave out the bend edge that leads to it.");
                walls.Add(next);tree.Add(e);grew=true;
            }
        }
        foreach(int e in bendEdges.Where(e=>!tree.Contains(e)))
        {
            var pair=model.Edges[e].Faces;
            if(walls.Contains(pair[0])&&walls.Contains(pair[1]))
                throw CadMessage.Failure("Kernel.ConvertBendsFormLoop","The bend edges close a loop of walls, which cannot be unfolded; make one of them a rip by leaving it out.");
            throw CadMessage.Failure("Kernel.ConvertWallNotReached","A bend edge is not reached from the fixed face across other bend edges; pick the edges in between, or leave it out.");
        }
        var plan=new ConversionPlan{Walls=[],Bends=tree,Rips=[]};
        try
        {
            for(int i=0;i<walls.Count;i++){token.ThrowIfCancellationRequested();plan.Walls.Add(ReadWall(model,walls[i],i,tree,walls));}
            foreach(int e in tree)
                if(Convexity(model,plan,e)>=0)
                    throw CadMessage.Failure("Kernel.ConvertBendEdgeConcave","A bend edge is concave or flat: only convex edges can be bent; leave it out.");
            var rips=new HashSet<int>();
            foreach(var wall in plan.Walls)foreach(var side in wall.Sides)
                if(!tree.Contains(side.Edge)&&model.Edges[side.Edge].Faces.Length==2&&model.Edges[side.Edge].Faces.All(walls.Contains)&&!IsSeam(model,side.Edge))rips.Add(side.Edge);
            plan.Rips.AddRange(rips.OrderBy(e=>model.Edges[e].Index));
            foreach(int e in plan.Rips)
                if(Convexity(model,plan,e)>=0)throw CadMessage.Failure("Kernel.ConvertRipConcave","Two walls meet at a concave edge that is not a bend; only convex corners can be ripped.");
            return plan;
        }
        catch{plan.Dispose();throw;}
    }

    /// <summary>Negative for a convex edge between two planar faces, positive for a concave one, zero when they lie in one plane.</summary>
    private static int Convexity(ConversionModel model,ConversionPlan plan,int e)
    {
        var edge=model.Edges[e];var a=model.Faces[edge.Faces[0]];var b=model.Faces[edge.Faces[1]];
        if(a.Normal.Dot(b.Normal)>1-ConvertAngleTolerance)return 0;
        // B runs behind A's plane from a convex edge: the direction square to the edge in B's plane, into B (read from B's outline), against A's normal.
        var into=plan.Walls.Single(w=>w.Face==edge.Faces[1]).Sides.First(s=>s.Edge==e).Inward;
        double side=into.Dot(a.Normal);
        return side<-1e-9?-1:side>1e-9?1:0;
    }
    private static bool IsSeam(ConversionModel model,int e)
    {
        var edge=model.Edges[e];return edge.Faces.Length==2&&model.Faces[edge.Faces[0]].Normal.Dot(model.Faces[edge.Faces[1]].Normal)>1-ConvertAngleTolerance;
    }

    /// <summary>A wall's outline: the straight sides of its outer boundary in order, each with the direction into the wall; its inner boundaries as holes.</summary>
    private static Wall ReadWall(ConversionModel model,int f,int order,List<int> bends,List<int> walls)
    {
        var face=model.Adjacency.Ancestors[f];var n=model.Faces[f].Normal;
        var sides=new List<(int Edge,Vector3d Start,Vector3d End)>();var holes=new List<Shape>();
        try
        {
            using var nativeFace=global::OCCT.TopoDSFunctions.Face(face);
            using var outer=global::OCCT.BRepTools.OuterWire(nativeFace);
            if(outer.IsNull())throw CadMessage.Failure("Kernel.ConvertWallOutlineCurved","A wall's outline must be made of straight edges.");
            using var wires=new global::OCCT.TopExp_Explorer(nativeFace,global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE);
            for(;wires.More();wires.Next())
            {
                using var current=wires.Current();var wire=global::OCCT.TopoDSFunctions.Wire(current);
                bool isOuter=wire.IsSame(outer);
                if(!isOuter)
                {
                    try
                    {
                        // A hole of the wall: no bend or rip may run along it.
                        using(var edges=new global::OCCT.TopExp_Explorer(wire,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
                            for(;edges.More();edges.Next())
                            {
                                using var edge=edges.Current();int e=model.EdgeOf.GetValueOrDefault(model.Index(edge),-1);
                                if(e>=0&&(bends.Contains(e)||model.Edges[e].Faces.Length==2&&model.Edges[e].Faces.All(walls.Contains)))
                                    throw CadMessage.Failure("Kernel.ConvertEdgeOnHole","A bend or rip would run along a hole in a wall; only the outer outline of a wall can be bent or ripped.");
                            }
                        holes.Add(new Shape(wire));
                    }
                    finally{wire.Dispose();}
                    continue;
                }
                try
                {
                    using var traversal=new global::OCCT.BRepTools_WireExplorer(wire,nativeFace);
                    for(;traversal.More();traversal.Next())
                    {
                        using var edge=traversal.Current();
                        int e=model.EdgeOf.GetValueOrDefault(model.Index(edge),-1);
                        if(e<0||!model.Edges[e].Straight)throw CadMessage.Failure("Kernel.ConvertWallOutlineCurved","A wall's outline must be made of straight edges.");
                        var item=model.Edges[e];
                        sides.Add(edge.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED?(e,item.End,item.Start):(e,item.Start,item.End));
                    }
                }
                finally{wire.Dispose();}
            }
            if(sides.Count<3)throw CadMessage.Failure("Kernel.ConvertWallOutlineCurved","A wall's outline must be made of straight edges.");
            double size=sides.Max(s=>(s.End-s.Start).Length);
            for(int i=0;i<sides.Count;i++)
                if((sides[i].End-sides[(i+1)%sides.Count].Start).Length>1e-6*Math.Max(1,size))
                    throw CadMessage.Failure("Kernel.ConvertWallOutlineCurved","A wall's outline must be made of straight edges.");
            // The outline runs counter-clockwise about the outward normal, the wall on its left; the area's sign says if it runs the other way.
            var origin=sides[0].Start;double area=0;
            foreach(var s in sides)area+=(s.Start-origin).Cross(s.End-origin).Dot(n)/2;
            double sense=area>=0?1:-1;
            var result=sides.Select(s=>new WallSide(s.Edge,s.Start,s.End,n.Cross((s.End-s.Start).Normalized())*sense)).ToArray();
            return new Wall{Face=f,Order=order,Sides=result,Holes=holes};
        }
        catch{foreach(var hole in holes)hole.Dispose();throw;}
    }

    /// <summary>The interior angle α of the convex corner between two walls at an edge, from their outward normals (θ = π − α between them).</summary>
    private static double InteriorAngle(Vector3d a,Vector3d b)=>Math.PI-Math.Acos(Math.Clamp(a.Dot(b),-1,1));

    private Shape ConvertedShape(ConversionModel model,ConversionPlan plan,SheetMetalConversionRecipe recipe,CancellationToken token,out string summary)
    {
        double t=recipe.Thickness,r=recipe.BendRadius,gap=recipe.RipGap;bool reversed=recipe.ReverseThickness;
        // The bend axis lies this far from the planes of the original faces: they are the outer skin, or with the thickness reversed the inner.
        double reach=reversed?r:r+t;
        var wallOf=plan.Walls.ToDictionary(w=>w.Face);
        double Area(Wall w)=>model.Faces[w.Face].Area;
        // Which wall runs to the corner at a rip: the larger with Overlap, the smaller with Underlap; the one nearer the fixed face on a tie.
        Wall Over(Wall a,Wall b)
        {
            double difference=Area(a)-Area(b);
            if(Math.Abs(difference)<=1e-9*Math.Max(1,Math.Max(Area(a),Area(b))))return a.Order<b.Order?a:b;
            bool larger=difference>0;return (recipe.Corner==SheetMetalRipCorner.Overlap)==larger?a:b;
        }
        foreach(var wall in plan.Walls)
        {
            var n=model.Faces[wall.Face].Normal;wall.Offsets=new double[wall.Sides.Length];
            for(int i=0;i<wall.Sides.Length;i++)
            {
                int e=wall.Sides[i].Edge;var edge=model.Edges[e];
                if(edge.Faces.Length!=2||!edge.Faces.All(wallOf.ContainsKey)||IsSeam(model,e)){wall.Offsets[i]=0;continue;}
                int other=edge.Faces[0]==wall.Face?edge.Faces[1]:edge.Faces[0];
                double alpha=InteriorAngle(n,model.Faces[other].Normal),theta=Math.PI-alpha;
                if(plan.Bends.Contains(e)){wall.Offsets[i]=reach*Math.Tan(theta/2);continue;}
                double sin=Math.Sin(alpha),cos=Math.Cos(alpha);
                bool over=Over(wall,wallOf[other])==wall;
                wall.Offsets[i]=reversed
                    ?over?-t*(1+cos)/sin:(cos>=0?gap:gap-t*cos)/sin
                    :over?(cos>0?t*cos/sin:0):(t+gap+Math.Max(0,t*cos))/sin;
            }
            MoveSides(wall,n);
        }
        var parts=new List<Shape>();double expected=0;int reliefs=0;
        try
        {
            var plates=new Dictionary<int,Shape>();
            try
            {
                foreach(var wall in plan.Walls)
                {
                    token.ThrowIfCancellationRequested();
                    plates[wall.Face]=WallPlate(model,wall,t,reversed);
                }
                var bendSolids=new List<Shape>();
                try
                {
                    foreach(int e in plan.Bends)
                    {
                        token.ThrowIfCancellationRequested();
                        var edge=model.Edges[e];var along=(edge.End-edge.Start).Normalized();
                        var a=wallOf[edge.Faces[0]];var b=wallOf[edge.Faces[1]];
                        (double Low,double High) Span(Wall w)
                        {
                            int i=Array.FindIndex(w.Sides,s=>s.Edge==e);var moved=w.Moved[i];
                            double p=(moved.Start-edge.Start).Dot(along),q=(moved.End-edge.Start).Dot(along);return (Math.Min(p,q),Math.Max(p,q));
                        }
                        var spanA=Span(a);var spanB=Span(b);
                        double low=Math.Max(spanA.Low,spanB.Low),high=Math.Min(spanA.High,spanB.High);
                        if(high-low<=1e-6)throw CadMessage.Failure("Kernel.ConvertBendTooShort","A bend would have no length left once the walls beside it are set back; use a smaller radius or thickness, or leave the edge out.");
                        var na=model.Faces[a.Face].Normal;var nb=model.Faces[b.Face].Normal;
                        double theta=Math.Acos(Math.Clamp(na.Dot(nb),-1,1));
                        var bisector=(na+nb)*-1;var axisOffset=bisector.Normalized()*(reach/Math.Cos(theta/2));
                        Vector3d Axis(double s)=>edge.Start+along*s+axisOffset;
                        bendSolids.Add(BendSolid(Axis(low),Axis(high),na,nb,r,t,theta));
                        expected+=theta*(high-low)*((r+t)*(r+t)-r*r)/2;
                        // Reliefs where a wall runs on past the end of the bend.
                        if(recipe.Relief!=SheetMetalReliefKind.Tear)
                            foreach(var (wall,span) in new[]{(a,spanA),(b,spanB)})
                            {
                                int i=Array.FindIndex(wall.Sides,s=>s.Edge==e);var inward=wall.Sides[i].Inward;var nw=model.Faces[wall.Face].Normal;
                                double setback=wall.Offsets[i],d=recipe.ReliefRatio*t;
                                Vector3d Tangent(double s)=>edge.Start+along*s+inward*setback;
                                foreach(var (from,to,end) in new[]{(Math.Max(span.Low,low-d),low,low),(high,Math.Min(span.High,high+d),high)})
                                {
                                    if(to-from<=1e-7)continue;
                                    // A relief as long as the run-on takes all of it: the cut then reaches past the wall's side, not along it.
                                    double first=end==low&&from<=span.Low+1e-9?from-1:from,last=end==high&&to>=span.High-1e-9?to+1:to;
                                    var cut=ReliefCut(Tangent(first),Tangent(last),inward,nw,d,recipe.Relief,Tangent(end==low?low-d/2:high+d/2),t,reversed);
                                    var plate=plates[wall.Face];
                                    try{var notched=plate.Cut(cut);plate.Dispose();plates[wall.Face]=notched;}
                                    finally{cut.Dispose();}
                                    reliefs++;
                                }
                            }
                    }
                    foreach(var plate in plates.Values)expected+=plate.InspectVolumeProperties().Mass;
                    // Fused in the order the walls are reached, so every part fused touches what is fused already: the fixed wall, then each bend and the wall it leads to.
                    parts.Add(plates[plan.Walls[0].Face]);
                    for(int i=0;i<plan.Bends.Count;i++){parts.Add(bendSolids[i]);parts.Add(plates[plan.Walls[i+1].Face]);}
                    plates.Clear();bendSolids.Clear();
                }
                finally{foreach(var solid in bendSolids)solid.Dispose();}
            }
            finally{foreach(var plate in plates.Values)plate.Dispose();}
            token.ThrowIfCancellationRequested();
            var result=parts[0].Clone();
            try
            {
                foreach(var part in parts.Skip(1)){token.ThrowIfCancellationRequested();var fused=result.Fuse(part);result.Dispose();result=fused;}
                using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(result,true,true))
                {
                    unify.Build();var unified=unify.Shape();
                    if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
                }
                if(Count(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1||!result.GetValidationReport(true,true).IsValid)
                    throw CadMessage.Failure("Kernel.ConvertNotOneSolid","The converted sheet metal is not one solid.");
                double actual=result.InspectVolumeProperties().Mass;
                if(Math.Abs(actual-expected)>Math.Max(1e-6,expected*1e-6))
                    throw CadMessage.Failure("Kernel.ConvertWallsCollide",FormattableString.Invariant($"The walls or bends of the sheet would run into each other (volume {actual:0.###} vs {expected:0.###} mm³); pick fewer bend edges, or use a smaller thickness or radius."),actual,expected);
                summary=string.Create(CultureInfo.InvariantCulture,
                    $"Converted to a {t:0.###} mm sheet{(reversed?" (thickness outside)":"")}: {plan.Walls.Count} walls, {plan.Bends.Count} bends of R {r:0.###} mm, {plan.Rips.Count} rips of {gap:0.###} mm, {reliefs} reliefs; K = {recipe.KFactor:0.###}.");
                return result;
            }
            catch{result.Dispose();throw;}
        }
        finally{foreach(var part in parts)part.Dispose();}
    }

    /// <summary>Moves every side of the wall's outline into the wall by its offset and joins the moved sides; parallel neighbours moved apart get a square step between them.</summary>
    private static void MoveSides(Wall wall,Vector3d normal)
    {
        var sides=wall.Sides;int count=sides.Length;
        double size=sides.Max(s=>(s.End-s.Start).Length);double tolerance=1e-9*Math.Max(1,size);
        // In the wall's plane: x along the first side, y = normal × x.
        var origin=sides[0].Start;var x=(sides[0].End-sides[0].Start).Normalized();var y=normal.Cross(x);
        (double X,double Y) Flat(Vector3d p)=>((p-origin).Dot(x),(p-origin).Dot(y));
        Vector3d Back((double X,double Y) p)=>origin+x*p.X+y*p.Y;
        var starts=new (double X,double Y)[count];var ends=new (double X,double Y)[count];
        var outline=new List<(double X,double Y)>();
        (double X,double Y) Direction(int i){var a=Flat(sides[i].Start);var b=Flat(sides[i].End);double l=double.Hypot(b.X-a.X,b.Y-a.Y);return ((b.X-a.X)/l,(b.Y-a.Y)/l);}
        (double X,double Y) Point(int i){var p=Flat(sides[i].Start);var w=Flat(origin+sides[i].Inward);return (p.X+w.X*wall.Offsets[i],p.Y+w.Y*wall.Offsets[i]);}
        for(int i=0;i<count;i++)
        {
            int previous=(i+count-1)%count;
            var d0=Direction(previous);var d1=Direction(i);var p0=Point(previous);var p1=Point(i);
            double cross=d0.X*d1.Y-d0.Y*d1.X;
            if(Math.Abs(cross)>1e-9)
            {
                double a=((p1.X-p0.X)*d1.Y-(p1.Y-p0.Y)*d1.X)/cross;
                var corner=(p0.X+d0.X*a,p0.Y+d0.Y*a);
                ends[previous]=corner;starts[i]=corner;outline.Add(corner);
                continue;
            }
            if(d0.X*d1.X+d0.Y*d1.Y<0)throw CadMessage.Failure("Kernel.ConvertWallOutlineCurved","A wall's outline must be made of straight edges.");
            // A straight run of two sides: where they meet, a step square to them when they move by different amounts.
            var vertex=Flat(sides[i].Start);var w0=Flat(origin+sides[previous].Inward);var w1=Flat(origin+sides[i].Inward);
            var a0=(vertex.X+w0.X*wall.Offsets[previous],vertex.Y+w0.Y*wall.Offsets[previous]);var a1=(vertex.X+w1.X*wall.Offsets[i],vertex.Y+w1.Y*wall.Offsets[i]);
            ends[previous]=a0;starts[i]=a1;outline.Add(a0);
            if(double.Hypot(a1.Item1-a0.Item1,a1.Item2-a0.Item2)>tolerance)outline.Add(a1);
        }
        // Every side keeps its direction and some length, and the moved outline does not cross itself.
        for(int i=0;i<count;i++)
        {
            var d=Direction(i);double length=(ends[i].X-starts[i].X)*d.X+(ends[i].Y-starts[i].Y)*d.Y;
            if(length<=1e-6*Math.Max(1,size))throw CadMessage.Failure("Kernel.ConvertWallTooSmall","A wall is too small for the thickness, the bend radius and the rip gap: use smaller values, or leave out a bend edge.");
        }
        for(int i=0;i<outline.Count;i++)
            for(int j=i+2;j<outline.Count;j++)
            {
                if(i==0&&j==outline.Count-1)continue;
                if(Cross(outline[i],outline[(i+1)%outline.Count],outline[j],outline[(j+1)%outline.Count]))
                    throw CadMessage.Failure("Kernel.ConvertWallTooSmall","A wall is too small for the thickness, the bend radius and the rip gap: use smaller values, or leave out a bend edge.");
            }
        wall.Moved=[..Enumerable.Range(0,count).Select(i=>(Back(starts[i]),Back(ends[i])))];
        wall.Outline=[..outline.Select(Back)];
    }
    private static bool Cross((double X,double Y) a,(double X,double Y) b,(double X,double Y) c,(double X,double Y) d)
    {
        static double Side((double X,double Y) p,(double X,double Y) q,(double X,double Y) r)=>(q.X-p.X)*(r.Y-p.Y)-(q.Y-p.Y)*(r.X-p.X);
        double d1=Side(c,d,a),d2=Side(c,d,b),d3=Side(a,b,c),d4=Side(a,b,d);
        return (d1>0&&d2<0||d1<0&&d2>0)&&(d3>0&&d4<0||d3<0&&d4>0);
    }

    /// <summary>The wall's plate: its moved outline extruded by the thickness into the solid (or out of it), with its holes cut through.</summary>
    private static Shape WallPlate(ConversionModel model,Wall wall,double t,bool reversed)
    {
        var normal=model.Faces[wall.Face].Normal;var through=reversed?normal:normal*-1;
        Shape plate;
        using(var face=PolygonFace(wall.Outline))
        {
            using var vector=new global::OCCT.gp_Vec(through.X*t,through.Y*t,through.Z*t);using var prism=new global::OCCT.BRepPrimAPI_MakePrism(face,vector);
            plate=prism.Shape();
        }
        try
        {
            foreach(var hole in wall.Holes)
            {
                using var native=global::OCCT.TopoDSFunctions.Wire(hole);
                using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(native,true);
                if(!maker.IsDone())throw CadMessage.Failure("Kernel.ConvertWallOutlineCurved","A wall's outline must be made of straight edges.");
                using var holeFace=maker.Face();
                using var shift=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(-through.X,-through.Y,-through.Z));
                using var placed=holeFace.Transformed(shift);
                using var vector=new global::OCCT.gp_Vec(through.X*(t+2),through.Y*(t+2),through.Z*(t+2));
                using var prism=new global::OCCT.BRepPrimAPI_MakePrism(placed,vector);using var tool=prism.Shape();
                var cut=plate.Cut(tool);plate.Dispose();plate=cut;
            }
            return plate;
        }
        catch{plate.Dispose();throw;}
    }

    private static Shape PolygonFace(IReadOnlyList<Vector3d> points)
    {
        var natives=points.Select(p=>new global::OCCT.gp_Pnt(p.X,p.Y,p.Z)).ToArray();
        try
        {
            using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();foreach(var p in natives)polygon.Add(p);polygon.Close();
            using var wire=polygon.Wire();using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
            if(!maker.IsDone())throw CadMessage.Failure("Kernel.ConvertWallTooSmall","A wall is too small for the thickness, the bend radius and the rip gap: use smaller values, or leave out a bend edge.");
            return maker.Face();
        }
        finally{foreach(var p in natives)p.Dispose();}
    }

    /// <summary>A bend: the cross-section of the plate end at the first wall (radii R to R + T from the axis along its normal), revolved by θ to the second wall.</summary>
    private static Shape BendSolid(Vector3d axisLow,Vector3d axisHigh,Vector3d na,Vector3d nb,double r,double t,double theta)
    {
        using var section=PolygonFace([axisLow+na*r,axisHigh+na*r,axisHigh+na*(r+t),axisLow+na*(r+t)]);
        var turn=na.Cross(nb).Normalized();
        using var origin=new global::OCCT.gp_Pnt(axisLow.X,axisLow.Y,axisLow.Z);using var direction=new global::OCCT.gp_Dir(turn.X,turn.Y,turn.Z);
        using var axis=new global::OCCT.gp_Ax1(origin,direction);using var revol=new global::OCCT.BRepPrimAPI_MakeRevol(section,axis,theta);
        return revol.Shape();
    }

    /// <summary>
    /// The relief cut into a wall beside the end of a bend: from <paramref name="from"/> to <paramref name="to"/> along the tangent line, d into
    /// the wall; an obround one is half as deep and ends in a half circle about <paramref name="middle"/>. Reaches past both faces of the plate.
    /// </summary>
    private static Shape ReliefCut(Vector3d from,Vector3d to,Vector3d inward,Vector3d normal,double d,SheetMetalReliefKind kind,Vector3d middle,double t,bool reversed)
    {
        var through=reversed?normal:normal*-1;var lift=through*-1;
        double depth=kind==SheetMetalReliefKind.Obround?d/2:d;
        // It starts outside the wall's moved side, where the wall has no material, so that it does not cut along that face.
        var outside=inward*-1;
        using var face=PolygonFace([from+outside+lift,to+outside+lift,to+inward*depth+lift,from+inward*depth+lift]);
        using var vector=new global::OCCT.gp_Vec(through.X*(t+2),through.Y*(t+2),through.Z*(t+2));
        using var prism=new global::OCCT.BRepPrimAPI_MakePrism(face,vector);var tool=prism.Shape();
        if(kind!=SheetMetalReliefKind.Obround)return tool;
        try
        {
            var centre=middle+inward*(d/2)+lift;
            using var origin=new global::OCCT.gp_Pnt(centre.X,centre.Y,centre.Z);using var direction=new global::OCCT.gp_Dir(through.X,through.Y,through.Z);
            using var frame=new global::OCCT.gp_Ax2(origin,direction);using var cylinder=new global::OCCT.BRepPrimAPI_MakeCylinder(frame,d/2,t+2);
            using var round=cylinder.Shape();
            var joined=tool.Fuse(round);tool.Dispose();return joined;
        }
        catch{tool.Dispose();throw;}
    }
}
