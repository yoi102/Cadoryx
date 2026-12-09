using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Db;

namespace Cadoryx.Kernel.Occt;

// No Cadoryx values or handles escape this inspector. The NuGet-only consumer compiles
// this same source to verify the original topology/adjacency contract independently.
internal static class NativeHoleInspector
{
    internal readonly record struct Point(double X,double Y,double Z)
    {
        internal static Point From(ModelPoint p)=>new(p.X,p.Y,p.Z);
        internal double Dot(Point b)=>X*b.X+Y*b.Y+Z*b.Z;
        internal Point Cross(Point b)=>new(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X);
        public static Point operator +(Point a,Point b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
        public static Point operator -(Point a,Point b)=>new(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        public static Point operator *(Point a,double b)=>new(a.X*b,a.Y*b,a.Z*b);
        internal double Length=>Math.Sqrt(Dot(this));
    }
    internal sealed record Evidence(int ShaftFace,int[] Faces,Point Entry,Point Direction,
        double Diameter,bool Through,double Depth,int Head,double HeadDiameter,double HeadDepth,double HeadAngle);
    internal sealed record CylinderEvidence(int Face,int[] Faces,int[] RingEdges,Point Origin,Point Direction,
        double Diameter,double Length,bool Internal);
    private sealed record InspectionResult(Evidence? Hole=null,CylinderEvidence? Cylinder=null);
    private sealed record Circle(Point Center,double Radius,Point Normal,Point Start,double Span);
    private sealed record End(int[] Edges,int Neighbor,Circle Circle,string Role);
    private sealed record Wall(int Face,int Index,bool Cone,End[] Ends,bool Internal);
    private static void Require(bool value,CadMessage message)
    {if(!value)throw message.On(new InvalidOperationException(message.Text));}
    private const double Tol=1e-6;
    private static Circle ExactCircle(Shape edge)
    {
        var range=edge.GetEdgeCurveSnapshot();
        Require(range.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Circle&&double.IsFinite(range.FirstParameter)&&
            double.IsFinite(range.LastParameter)&&range.LastParameter-range.FirstParameter is >1e-5&&
            range.LastParameter-range.FirstParameter<=Math.Tau+1e-7,new CadMessage("Kernel.HoleInvalidCircularBoundary","Invalid analytic circular boundary."));
        double span=range.LastParameter-range.FirstParameter;
        var p=Point.From(edge.EvaluateEdge(range.FirstParameter+span*.2).Point);
        var a=Point.From(edge.EvaluateEdge(range.FirstParameter+span*.5).Point)-p;
        var b=Point.From(edge.EvaluateEdge(range.FirstParameter+span*.8).Point)-p;
        var cross=a.Cross(b);double square=cross.Dot(cross);
        Require(double.IsFinite(square)&&square>1e-14,new CadMessage("Kernel.HoleDegenerateCircularBoundary","Degenerate circular boundary."));
        var center=p+(b.Cross(cross)*a.Dot(a)+cross.Cross(a)*b.Dot(b))*(1/(2*square));
        double radius=(p-center).Length;
        Require(double.IsFinite(radius)&&radius>1e-6&&radius<=500000,new CadMessage("Kernel.HoleInvalidBoreRadius","Invalid bore radius."));
        return new(center,radius,cross*(1/Math.Sqrt(square)),Point.From(edge.EvaluateEdge(range.FirstParameter).Point),span);
    }
    /// <summary>
    /// 2026-12-09 (A5 of docs/CAD_WORKFLOW_COMPARISON.md): a bore cut by extruding a sketch circle is a surface of linear extrusion, which
    /// OCCT keeps as such, not a cylinder. It is one exactly when its section (the constant-V iso curve, the extruded curve) is an exact
    /// circle and its generator (the constant-U iso curve) an exact line along that circle's axis. The section at the middle of the face,
    /// or null when the face is not that.
    /// </summary>
    private static Circle? SweptCylinder(Shape face,double u0,double u1,double v0,double v1)
    {
        if(!double.IsFinite(u0)||!double.IsFinite(u1)||!double.IsFinite(v0)||!double.IsFinite(v1)||v1-v0<=1e-9)return null;
        try
        {
            using var section=SurfaceModeling.CreateIsoEdge(face,SurfaceIsoDirection.ConstantV,(v0+v1)/2,new(u0,u1));
            using var generator=SurfaceModeling.CreateIsoEdge(face,SurfaceIsoDirection.ConstantU,(u0+u1)/2,new(v0,v1));
            var line=generator.GetEdgeCurveSnapshot();
            if(section.GetEdgeCurveSnapshot().CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Circle||line.CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line)return null;
            var circle=ExactCircle(section);
            var along=Point.From(generator.EvaluateEdge(line.LastParameter).Point)-Point.From(generator.EvaluateEdge(line.FirstParameter).Point);
            if(!(along.Length>1e-9))return null;
            return Math.Abs(Math.Abs(along.Dot(circle.Normal)/along.Length)-1)<1e-9?circle:null;
        }
        catch(Exception e) when(e is InvalidOperationException or ArgumentException){return null;}
    }
    /// <summary>
    /// An arc of the rim of a swept bore (2026-12-09, A5). Where the bore meets a face the boolean fits a curve, so the rim is no exact
    /// circle; the circle it stands for is exact: the one the bore's exact cylinder and the plane across its axis meet in. The edge is
    /// that circle when every sample of it lies on it within the edge's own tolerance and turns one way about the axis; its start and
    /// its turn are read from the samples, as an exact circle's are from its parameters.
    /// </summary>
    private static Circle SweptArc(Shape edge,Point center,Point axis,double radius)
    {
        var range=edge.GetEdgeCurveSnapshot();
        var invalid=new CadMessage("Kernel.HoleInvalidCircularBoundary","Invalid analytic circular boundary.");
        Require(double.IsFinite(range.FirstParameter)&&double.IsFinite(range.LastParameter)&&range.LastParameter-range.FirstParameter>1e-9,invalid);
        double tolerance;
        using(var exact=global::OCCT.TopoDSFunctions.Edge(edge))tolerance=Math.Max(Tol,global::OCCT.BRep_Tool.Tolerance(exact));
        var start=Point.From(edge.EvaluateEdge(range.FirstParameter).Point);
        var x=start-center;x-=axis*x.Dot(axis);Require(x.Length>1e-9,invalid);x*=1/x.Length;var y=axis.Cross(x);
        const int samples=64;double turned=0,previous=0;
        for(int i=0;i<=samples;i++)
        {
            var p=(i==0?start:Point.From(edge.EvaluateEdge(range.FirstParameter+(range.LastParameter-range.FirstParameter)*i/samples).Point))-center;
            double along=p.Dot(axis);var radial=p-axis*along;
            Require(Math.Abs(along)<=tolerance&&Math.Abs(radial.Length-radius)<=tolerance,invalid);
            double angle=Math.Atan2(radial.Dot(y),radial.Dot(x));
            if(i>0)
            {
                double step=angle-previous;if(step>Math.PI)step-=Math.Tau;else if(step<-Math.PI)step+=Math.Tau;
                Require(Math.Abs(step)<Math.PI/2&&(turned==0||step==0||Math.Sign(step)==Math.Sign(turned)),invalid);turned+=step;
            }
            previous=angle;
        }
        Require(Math.Abs(turned)>1e-5&&Math.Abs(turned)<=Math.Tau+1e-7,invalid);
        return new(center,radius,turned>0?axis:axis*-1,start,Math.Abs(turned));
    }
    /// <summary>
    /// The arcs of a swept bore's rim on the face next to it (2026-12-09, A5): that face must be a plane across the bore's axis, and the
    /// rim's circle is centred where the axis meets it, of the bore's radius.
    /// </summary>
    private static Func<Shape,Circle> SweptRim(Shape neighbor,Circle bore)
    {
        var plane=neighbor.GetFaceSurfaceSnapshot();var invalid=new CadMessage("Kernel.HoleInvalidCircularBoundary","Invalid analytic circular boundary.");
        Require(plane.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane&&double.IsFinite(plane.FirstUParameter+plane.LastUParameter+plane.FirstVParameter+plane.LastVParameter),invalid);
        var at=neighbor.EvaluateFace((plane.FirstUParameter+plane.LastUParameter)/2,(plane.FirstVParameter+plane.LastVParameter)/2);
        var normal=Point.From(at.Normal);Require(normal.Length>1e-12,invalid);normal*=1/normal.Length;
        double across=bore.Normal.Dot(normal);Require(Math.Abs(Math.Abs(across)-1)<1e-9,invalid);
        var center=bore.Center+bore.Normal*((Point.From(at.Point)-bore.Center).Dot(normal)/across);
        return edge=>SweptArc(edge,center,bore.Normal,bore.Radius);
    }
    internal static Evidence Inspect(Shape shape,int selectedIndex,CancellationToken token=default)
        =>InspectCore(shape,selectedIndex,token,cylinderOnly:false).Hole!;
    internal static CylinderEvidence InspectCylinder(Shape shape,int selectedIndex,CancellationToken token=default)
        =>InspectCore(shape,selectedIndex,token,cylinderOnly:true).Cylinder!;
    private static InspectionResult InspectCore(Shape shape,int selectedIndex,CancellationToken token,bool cylinderOnly)
    {
        token.ThrowIfCancellationRequested();
        Require(NativeBrep.IsValid(shape)&&shape.GetTopologySummary().UniqueCounts.SolidCount==1&&
            shape.InspectVolumeProperties().Mass>0,
            new CadMessage("Kernel.HoleInspectionNeedsOneSolid","Manufacturing inspection requires exactly one valid positively oriented solid."));
        using var original=TopologySnapshot.Create(shape);
        Require(original.Topology.Count<=100000,new CadMessage("Kernel.HoleTopologyBudgetExceeded","Hole inspection topology budget exceeded."));
        using var map=shape.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        using var vertices=shape.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        Require(map.Ancestors.Count<=4096&&vertices.Ancestors.Count<=8192,new CadMessage("Kernel.HoleAdjacencyBudgetExceeded","Manufacturing hole adjacency budget exceeded."));
        Dictionary<int,int>? vertexEdgeIndices=null;
        var indexCache=new Dictionary<int,int>();
        int Index(int f)
        {
            if(indexCache.TryGetValue(f,out int cached))return cached;
            token.ThrowIfCancellationRequested();int value=NativeTopologyEditing.FindTopologyIndex(shape,map.Ancestors[f]);
            Require(value>=0,new CadMessage("Kernel.HoleAdjacencyLostFace","Adjacency lost original face identity."));indexCache.Add(f,value);return value;
        }
        int selected=-1;
        for(int f=0;f<map.Ancestors.Count;f++)if(Index(f)==selectedIndex)
        {Require(selected<0,new CadMessage("Kernel.HoleAmbiguousFace","Ambiguous original face identity."));selected=f;}
        Require(selected>=0,new CadMessage("Kernel.HoleWallNotInSolid","Selected cylindrical wall is not in the original solid."));
        Circle Ring(int[] edges,Func<Shape,Circle>? arc=null)
        {
            var circles=edges.Select(e=>(arc??ExactCircle)(map.Items[e])).ToArray();var first=circles[0];
            var x=(first.Start-first.Center)*(1/first.Radius);var y=first.Normal.Cross(x);
            var intervals=new List<(double Start,double End)>();var degree=new Dictionary<int,int>();
            foreach(int e in edges)
            {
                token.ThrowIfCancellationRequested();int originalEdge=NativeTopologyEditing.FindTopologyIndex(shape,map.Items[e]);
                Require(originalEdge>=0,new CadMessage("Kernel.HoleRingEdgeLostTopology","Ring edge lost original topology identity."));
                if(vertexEdgeIndices is null)
                {
                    vertexEdgeIndices=[];
                    for(int i=0;i<vertices.Ancestors.Count;i++)
                    {
                        token.ThrowIfCancellationRequested();int identity=NativeTopologyEditing.FindTopologyIndex(shape,vertices.Ancestors[i]);
                        Require(identity>=0&&vertexEdgeIndices.TryAdd(identity,i),new CadMessage("Kernel.HoleAmbiguousEdgeVertex","Ambiguous original edge/vertex identity."));
                    }
                }
                Require(vertexEdgeIndices.TryGetValue(originalEdge,out int owner),new CadMessage("Kernel.HoleRingEdgeNoVertex","Ring edge has no original vertex adjacency."));
                var ends=vertices.GetItemIndices(owner).ToArray();
                Require(ends.Length==(edges.Length==1?1:2),new CadMessage("Kernel.HoleRingNotClosedChain","Circular ring endpoints do not form an original closed chain."));
                foreach(int vtx in ends)degree[vtx]=degree.GetValueOrDefault(vtx)+1;
            }
            Require(degree.Values.All(d=>d==(edges.Length==1?1:2)),new CadMessage("Kernel.HoleRingOpenOrBranched","Circular ring endpoints are open or branched."));
            foreach(var circle in circles)
            {
                Require((circle.Center-first.Center).Length<Tol&&Math.Abs(circle.Radius-first.Radius)<Tol&&
                    Math.Abs(circle.Normal.Dot(first.Normal))>1-1e-8,new CadMessage("Kernel.HoleRingPiecesDiffer","Circular ring pieces differ in plane or radius."));
                var radial=circle.Start-first.Center;
                double start=Math.Atan2(radial.Dot(y),radial.Dot(x));
                if(circle.Normal.Dot(first.Normal)<0)start-=circle.Span;
                start=(start%Math.Tau+Math.Tau)%Math.Tau;if(start>Math.Tau-1e-7)start=0;
                double end=start+circle.Span;
                intervals.Add((start,Math.Min(end,Math.Tau)));if(end>Math.Tau+1e-7)intervals.Add((0,end-Math.Tau));
            }
            double covered=0;
            foreach(var interval in intervals.OrderBy(i=>i.Start))
            {Require(Math.Abs(interval.Start-covered)<1e-7,new CadMessage("Kernel.HoleRingGapOrOverlap","Circular ring has a gap or overlapping arc."));covered=interval.End;}
            Require(Math.Abs(covered-Math.Tau)<1e-7,new CadMessage("Kernel.HoleBoundaryNotFullTurn","Circular boundary does not cover one full revolution."));
            return first;
        }
        var wallCache=new Dictionary<int,Wall>();
        Wall ReadWall(int f,bool allowCone,bool allowOuter=false)
        {
            token.ThrowIfCancellationRequested();
            if(wallCache.TryGetValue(f,out var cached))
            {Require(allowCone||!cached.Cone,new CadMessage("Kernel.HoleSelectShaftNotRecess","Select the cylindrical shaft, not the conical recess."));
                if(!cylinderOnly&&!allowOuter)Require(cached.Internal,new CadMessage("Kernel.HoleSurfaceIsOuterMaterial","The selected surface is outer material, not an inward bore wall."));return cached;}
            var face=map.Ancestors[f];var surface=face.GetFaceSurfaceSnapshot();
            bool cone=surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone;
            // A bore extruded from a sketch circle is a cylinder swept along its axis (2026-12-09, A5); its rims are fitted curves.
            var swept=surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion?
                SweptCylinder(face,surface.FirstUParameter,surface.LastUParameter,surface.FirstVParameter,surface.LastVParameter):null;
            Require(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder||swept is not null||allowCone&&cone,new CadMessage("Kernel.HoleSelectCompleteBore","Select a complete cylindrical bore wall."));
            Require(double.IsFinite(surface.FirstUParameter)&&double.IsFinite(surface.LastUParameter)&&
                Math.Abs(surface.LastUParameter-surface.FirstUParameter-Math.Tau)<1e-7,
                new CadMessage("Kernel.HolePartiallyCutWall","A partially cut wall cannot supply a complete manufacturing hole."));
            var items=map.GetItemIndices(f).ToArray();Require(items.Length is >=2 and <=16,new CadMessage("Kernel.HoleBoundaryBudgetUnsupported","Unsupported cylindrical/conical boundary budget."));
            var ends=new List<End>();var circular=new Dictionary<int,List<int>>();
            foreach(int e in items)
            {
                var edge=map.Items[e];var type=edge.GetEdgeCurveSnapshot().CurveType;
                var neighbors=map.GetAncestorIndices(e).ToArray().Distinct().ToArray();
                Require(neighbors.Contains(f),new CadMessage("Kernel.HoleBrokenAdjacency","Broken original edge/face adjacency."));
                if(type==global::OCCT.GeomAbs_CurveType.GeomAbs_Line)
                {Require(neighbors.Length==1,new CadMessage("Kernel.HoleOpenSideNotSeam","An open-side line cannot be treated as a periodic seam."));continue;}
                Require(neighbors.Length==2,new CadMessage("Kernel.HoleBoundaryNeedsOneFace","Circular boundary needs exactly one distinct adjacent face."));
                int n=neighbors.Single(x=>x!=f);if(!circular.TryGetValue(n,out var group))circular.Add(n,group=[]);group.Add(e);
            }
            foreach(var pair in circular)
            {
                int n=pair.Key;var edgeIds=pair.Value.Order().ToArray();
                var neighbor=map.Ancestors[n];string role="transition";
                var circle=swept is {} bore?Ring(edgeIds,SweptRim(neighbor,bore)):Ring(edgeIds);
                if(neighbor.GetFaceSurfaceSnapshot().SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
                {
                    var projections=SurfaceModeling.ProjectPoint(neighbor,new(circle.Center.X,circle.Center.Y,circle.Center.Z),limitToFace:false);
                    Require(projections.Count==1&&projections[0].Distance<Tol,new CadMessage("Kernel.HoleNoUniqueCenterProjection","No unique planar boundary center projection."));
                    role=projections[0].DomainState switch
                    {SurfaceDomainState.Outside=>"aperture",SurfaceDomainState.Inside=>"cap",_=>"unproved"};
                }
                ends.Add(new(edgeIds,n,circle,role));
            }
            Require(ends.Count==2,new CadMessage("Kernel.HoleWallNeedsTwoEnds","The wall needs two complete circular ends."));
            var axis=ends[1].Circle.Center-ends[0].Circle.Center;
            Require(axis.Length>1e-6&&axis.Length<=1e6,new CadMessage("Kernel.HoleInvalidWallDepth","Invalid finite wall depth."));axis*=1/axis.Length;
            double v=(surface.FirstVParameter+surface.LastVParameter)/2;
            using var iso=SurfaceModeling.CreateIsoEdge(face,SurfaceIsoDirection.ConstantV,v,
                new(surface.FirstUParameter,surface.LastUParameter));
            var mid=ExactCircle(iso);
            Require((mid.Center-ends[0].Circle.Center).Cross(axis).Length<Tol,new CadMessage("Kernel.HoleWallCentersNotCoaxial","Wall centers do not share one exact axis."));
            bool? inward=null;
            for(int j=1;j<=3;j++)
            {
                var at=face.EvaluateFace(surface.FirstUParameter+(surface.LastUParameter-surface.FirstUParameter)*j/4,v);
                var radial=Point.From(at.Point)-mid.Center;
                double dot=radial.Dot(Point.From(at.Normal));
                Require(double.IsFinite(dot)&&Math.Abs(dot)>(cone?1e-5:.99)*mid.Radius&&
                    (inward is null||inward==(dot<0)),new CadMessage("Kernel.HoleWallOrientationInconsistent","Cylinder/cone wall orientation is inconsistent."));
                inward=dot<0;
                if(!cylinderOnly&&!allowOuter)Require(inward.Value,new CadMessage("Kernel.HoleSurfaceIsOuterMaterial","The selected surface is outer material, not an inward bore wall."));
            }
            if(!cone)Require(Math.Abs(ends[0].Circle.Radius-ends[1].Circle.Radius)<Tol&&
                Math.Abs(mid.Radius-ends[0].Circle.Radius)<Tol,new CadMessage("Kernel.HoleCylinderRadiusInconsistent","Cylinder radius is inconsistent."));
            var wall=new Wall(f,Index(f),cone,ends.ToArray(),inward!.Value);wallCache.Add(f,wall);return wall;
        }
        var shaft=ReadWall(selected,false);
        if(cylinderOnly)
        {
            var a=shaft.Ends[0].Circle.Center;var delta=shaft.Ends[1].Circle.Center-a;double length=delta.Length;
            var faces=new[]{Index(selected),Index(shaft.Ends[0].Neighbor),Index(shaft.Ends[1].Neighbor)}.Distinct().Order().ToArray();
            Require(faces.Length==3,new CadMessage("Kernel.HoleSizeWallNeedsNeighbors","A finite size wall requires two distinct original end neighbors."));
            var ringEdges=shaft.Ends.SelectMany(e=>e.Edges).Select(e=>NativeTopologyEditing.FindTopologyIndex(shape,map.Items[e])).Order().ToArray();
            Require(ringEdges.All(e=>e>=0)&&ringEdges.Distinct().Count()==ringEdges.Length,new CadMessage("Kernel.HoleSizeRingIdentitiesInvalid","Size ring identities are invalid."));
            using var checkedShape=TopologySnapshot.Create(shape);Require(checkedShape.Fingerprint==original.Fingerprint,new CadMessage("Kernel.HoleSizeInspectionChangedBRep","Size inspection changed the BRep."));
            token.ThrowIfCancellationRequested();
            return new(Cylinder:new(selectedIndex,faces,ringEdges,a,delta*(1/length),shaft.Ends[0].Circle.Radius*2,length,shaft.Internal));
        }
        var used=new HashSet<int>{selected};int head=0;double headDiameter=0,headDepth=0,headAngle=0;
        End? entry=null,bottom=null;
        foreach(var end in shaft.Ends)
        {
            var neighbor=map.Ancestors[end.Neighbor];var type=neighbor.GetFaceSurfaceSnapshot().SurfaceType;
            Wall? recess=null;End? shoulderEnd=null;
            if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)
            {
                recess=ReadWall(end.Neighbor,true);
                shoulderEnd=recess.Ends.SingleOrDefault(e=>e.Edges.SequenceEqual(end.Edges)&&e.Neighbor==selected);
                Require(shoulderEnd is not null,new CadMessage("Kernel.HoleRecessLacksShaftEdge","Conical recess lacks the exact shared shaft edge."));
                head=2;
            }
            else if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            {
                // A planar annulus with exactly these two original circular edges is a shoulder.
                // Similar centers/radii on unrelated faces never establish this relationship.
                var planeEdges=map.GetItemIndices(end.Neighbor).ToArray();
                // The rim of a swept bore is a fitted curve (2026-12-09, A5): it counts as round when the bore beside it is a swept cylinder.
                bool Round(int e)
                {
                    if(map.Items[e].GetEdgeCurveSnapshot().CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Circle)return true;
                    var beside=map.GetAncestorIndices(e).ToArray().Where(x=>x!=end.Neighbor).Distinct().ToArray();
                    if(beside.Length!=1)return false;
                    var wall=map.Ancestors[beside[0]];var s=wall.GetFaceSurfaceSnapshot();
                    return s.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion&&
                        SweptCylinder(wall,s.FirstUParameter,s.LastUParameter,s.FirstVParameter,s.LastVParameter) is not null;
                }
                if(neighbor.GetTopologySummary().UniqueCounts.WireCount==2&&planeEdges.Length is >=2 and <=16&&planeEdges.All(Round))
                {
                    var otherEdges=planeEdges.Except(end.Edges).ToArray();Require(otherEdges.Length>0,new CadMessage("Kernel.HoleUnsupportedPlanarBoundary","Unsupported planar circular boundary."));
                    var adjacent=otherEdges.SelectMany(e=>map.GetAncestorIndices(e).ToArray()).Where(f=>f!=end.Neighbor).Distinct().ToArray();
                    Require(adjacent.Length==1,new CadMessage("Kernel.HoleAmbiguousShoulder","Ambiguous recess shoulder adjacency."));
                    var candidate=ReadWall(adjacent[0],false,allowOuter:true);
                    // The two circular bounds of a tube's end face join the bore and the
                    // exterior cylinder. An outward wall is not a counterbore recess.
                    if(candidate.Internal)
                    {
                        recess=candidate;
                        shoulderEnd=recess.Ends.SingleOrDefault(e=>e.Edges.SequenceEqual(otherEdges.Order())&&e.Neighbor==end.Neighbor);
                        Require(shoulderEnd is not null,new CadMessage("Kernel.HoleCounterboreLacksShoulder","Counterbore lacks its original shoulder edge."));
                        used.Add(end.Neighbor);head=1;
                    }
                }
            }
            if(recess is not null)
            {
                Require(entry is null&&recess.Face!=selected,new CadMessage("Kernel.HoleMultipleRecesses","Multiple recesses require a separately supported hole definition."));
                used.Add(recess.Face);var opening=recess.Ends.Single(e=>e!=shoulderEnd);
                Require(opening.Role=="aperture"&&map.Ancestors[opening.Neighbor].GetFaceSurfaceSnapshot().SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane,
                    new CadMessage("Kernel.HoleRecessNeedsPlanarAperture","Recess must open on a proved bounded planar aperture."));
                Require(opening.Circle.Radius>shaft.Ends[0].Circle.Radius+Tol,
                    new CadMessage("Kernel.HoleSelectShaftNotCounterbore","Select the smaller cylindrical shaft, not the counterbore wall."));
                var shaftAxis=shaft.Ends[1].Circle.Center-shaft.Ends[0].Circle.Center;shaftAxis*=1/shaftAxis.Length;
                var offset=opening.Circle.Center-end.Circle.Center;
                Require(offset.Length>1e-6&&offset.Cross(shaftAxis).Length<Tol&&
                    (shoulderEnd!.Circle.Center-end.Circle.Center).Length<Tol,
                    new CadMessage("Kernel.HoleHeadNotCoaxial","Head and shaft are not coaxial at the exact shared shoulder."));
                var other=shaft.Ends.Single(e=>e!=end);
                Require(offset.Dot(other.Circle.Center-end.Circle.Center)<-1e-12,new CadMessage("Kernel.HoleRecessOverlapsShaft","Recess overlaps the shaft interior."));
                if(recess.Cone)Require(Math.Abs(shoulderEnd!.Circle.Radius-end.Circle.Radius)<Tol,
                    new CadMessage("Kernel.HoleConicalRecessRadiusDiffers","Conical recess radius differs at the original shared edge."));
                headDiameter=opening.Circle.Radius*2;headDepth=offset.Length;
                if(recess.Cone)headAngle=2*Math.Atan((opening.Circle.Radius-end.Circle.Radius)/headDepth);
                entry=opening;bottom=other;
            }
        }
        if(entry is null)
        {
            Require(shaft.Ends.All(e=>e.Role is "aperture" or "cap")&&shaft.Ends.Any(e=>e.Role=="aperture"),
                new CadMessage("Kernel.HoleClosedCavity","Closed cavities or unsupported transitions are not manufacturing holes."));
            // A plain through hole has two equally valid ends. Choose the original surface's
            // first finite V end; the persisted direction remains evidence of this same BRep.
            entry=shaft.Ends.First(e=>e.Role=="aperture");bottom=shaft.Ends.Single(e=>e!=entry);
        }
        Require(bottom!.Role is "aperture" or "cap",new CadMessage("Kernel.HoleBottomUnproved","Unproved hole bottom."));
        used.Add(entry.Neighbor);used.Add(bottom.Neighbor);
        var direction=bottom.Circle.Center-entry.Circle.Center;double depth=direction.Length;direction*=1/depth;
        Require(double.IsFinite(depth)&&depth is >1e-6 and <=1e6,new CadMessage("Kernel.HoleInvalidDepth","Invalid complete hole depth."));
        using var after=TopologySnapshot.Create(shape);Require(after.Fingerprint==original.Fingerprint,new CadMessage("Kernel.HoleInspectionChangedBRep","Hole inspection changed the BRep."));
        token.ThrowIfCancellationRequested();
        return new(Hole:new(selectedIndex,used.Select(Index).Order().ToArray(),entry.Circle.Center,direction,
            shaft.Ends[0].Circle.Radius*2,bottom.Role=="aperture",depth,head,headDiameter,headDepth,headAngle));
    }
}
