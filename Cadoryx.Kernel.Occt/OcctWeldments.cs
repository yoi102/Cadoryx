using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>Weldment structural members (mitred sections along a path) and fillet weld beads between touching bodies.</summary>
public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateStructuralMember(StructuralMemberRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var shape=StructuralMemberShape(recipe,token);
        using var stored=OcctGeometryBridge.StoreShape(shape,assets);
        if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.StructuralMemberNotOneSolid","The structural member did not produce one connected solid.");
        var segments=recipe.Segments();
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("WELDMENT.MEMBER",FormattableString.Invariant(
                $"{recipe.Kind} {recipe.Width:0.###}×{recipe.Height:0.###}×{recipe.Wall:0.###}: {segments.Length} pieces, cut lengths {string.Join(", ",segments.Select(s=>((s.End-s.Start).Length).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)))} mm (centre line), section {recipe.SectionArea:0.###} mm².")),
             new("HISTORY.UNSUPPORTED","Weldment topology history is not composed; reselect final topology explicitly.")]);
    }

    internal Shape StructuralMemberShape(StructuralMemberRecipe recipe,CancellationToken token)
    {
        var section=StructuralSection(recipe);
        var segments=recipe.Segments();int n=segments.Length;
        double reach=Math.Sqrt(recipe.Width*recipe.Width+Math.Max(recipe.Height,recipe.Width)*Math.Max(recipe.Height,recipe.Width));
        var parts=new List<Shape>();
        try
        {
            for(int i=0;i<n;i++)
            {
                token.ThrowIfCancellationRequested();
                var (a,b)=segments[i];var d=StructuralMemberRecipe.Direction(segments[i]);double length=(b-a).Length;
                bool startMitre=recipe.Closed||i>0,endMitre=recipe.Closed||i<n-1;
                var previous=startMitre?StructuralMemberRecipe.Direction(segments[(i-1+n)%n]):d;
                var next=endMitre?StructuralMemberRecipe.Direction(segments[(i+1)%n]):d;
                // A mitre plane through the vertex bisects the turn; the section reaches past it by at most reach·tan(φ/2).
                double Reach(Vector3d other)=>reach*Math.Tan(Math.Acos(Math.Clamp(d.Dot(other),-1,1))/2)+1;
                double before=startMitre?Reach(previous):0,after=endMitre?Reach(next):0;
                var up=Math.Abs(d.Z)>0.999?new Vector3d(1,0,0):Vector3d.UnitZ;
                var y=(up-d*up.Dot(d)).Normalized();var x=y.Cross(d);
                var frame=new RigidTransform3d(a,FromBasis(x,y,d)*Quaterniond.FromAxisAngle(Vector3d.UnitZ,recipe.RotationDegrees*Math.PI/180))*RigidTransform3d.Translate(0,0,-before);
                var piece=Create(new ExtrudeRecipe(section,length+before+after,frame),new MemoryAssetStore(),token);
                try
                {
                    if(endMitre){using var beyond=BeyondPlane(piece,new RigidTransform3d(b,NormalRotation((d+next).Normalized())));var cut=piece.Cut(beyond);piece.Dispose();piece=cut;}
                    if(startMitre){using var beyond=BeyondPlane(piece,new RigidTransform3d(a,NormalRotation((previous+d).Normalized()*-1)));var cut=piece.Cut(beyond);piece.Dispose();piece=cut;}
                    parts.Add(piece);
                }
                catch{piece.Dispose();throw;}
            }
            var result=parts[0].Clone();
            try
            {
                foreach(var part in parts.Skip(1)){token.ThrowIfCancellationRequested();var fused=result.Fuse(part);result.Dispose();result=fused;}
                using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(result,true,true))
                {
                    unify.Build();var unified=unify.Shape();
                    if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
                }
                // Mitred pieces only touch, so the member volume is exactly section area × centre-line length.
                double expected=recipe.SectionArea*recipe.Length,actual=result.InspectVolumeProperties().Mass;
                if(Math.Abs(actual-expected)>Math.Max(1e-6,expected*1e-6))
                    throw CadMessage.Failure("Kernel.MemberPiecesOverlap",$"Member pieces overlap ({actual:0.###} vs {expected:0.###} mm³); the path is too tight for this section.",actual,expected);
                return result;
            }
            catch{result.Dispose();throw;}
        }
        finally{foreach(var part in parts)part.Dispose();}
    }

    /// <summary>The section in its own plane, centred on its centroid: x across, y along the member’s height axis.</summary>
    private static SketchProfile StructuralSection(StructuralMemberRecipe recipe)
    {
        double w=recipe.Width,h=recipe.Height,t=recipe.Wall;
        static System.Collections.Immutable.ImmutableArray<Point2d> Rect(double halfW,double halfH)=>[new(-halfW,-halfH),new(halfW,-halfH),new(halfW,halfH),new(-halfW,halfH)];
        static System.Collections.Immutable.ImmutableArray<Point2d> Centred(Point2d[] points)
        {
            double area=0,cx=0,cy=0;
            for(int i=0;i<points.Length;i++)
            {
                var a=points[i];var b=points[(i+1)%points.Length];double cross=a.X*b.Y-b.X*a.Y;
                area+=cross;cx+=(a.X+b.X)*cross;cy+=(a.Y+b.Y)*cross;
            }
            area/=2;cx/=6*area;cy/=6*area;
            return [..points.Select(p=>new Point2d(p.X-cx,p.Y-cy))];
        }
        var origin=new Point2d(0,0);
        return recipe.Kind switch
        {
            StructuralProfileKind.RectangularTube=>new SketchProfile(Rect(w/2,h/2),null,[],[Rect(w/2-t,h/2-t)]),
            StructuralProfileKind.RoundTube=>new SketchProfile([],new(origin,w/2),[new(origin,w/2-t)]),
            StructuralProfileKind.Angle=>new SketchProfile(Centred([new(0,0),new(w,0),new(w,t),new(t,t),new(t,h),new(0,h)])),
            StructuralProfileKind.Channel=>new SketchProfile(Centred([new(0,0),new(w,0),new(w,t),new(t,t),new(t,h-t),new(w,h-t),new(w,h),new(0,h)])),
            StructuralProfileKind.IBeam=>new SketchProfile([new(-w/2,-h/2),new(w/2,-h/2),new(w/2,-h/2+t),new(t/2,-h/2+t),new(t/2,h/2-t),new(w/2,h/2-t),
                new(w/2,h/2),new(-w/2,h/2),new(-w/2,h/2-t),new(-t/2,h/2-t),new(-t/2,-h/2+t),new(-w/2,-h/2+t)]),
            StructuralProfileKind.FlatBar=>new SketchProfile(Rect(w/2,h/2)),
            _=>SketchProfile.FromCircle(origin,w/2)
        };
    }

    /// <summary>Rotation whose columns are the given orthonormal basis vectors.</summary>
    private static Quaterniond FromBasis(Vector3d x,Vector3d y,Vector3d z)
    {
        double m00=x.X,m01=y.X,m02=z.X,m10=x.Y,m11=y.Y,m12=z.Y,m20=x.Z,m21=y.Z,m22=z.Z,trace=m00+m11+m22;
        if(trace>0){double s=0.5/Math.Sqrt(trace+1);return new((m21-m12)*s,(m02-m20)*s,(m10-m01)*s,0.25/s);}
        if(m00>m11&&m00>m22){double s=2*Math.Sqrt(1+m00-m11-m22);return new(0.25*s,(m01+m10)/s,(m02+m20)/s,(m21-m12)/s);}
        if(m11>m22){double s=2*Math.Sqrt(1+m11-m00-m22);return new((m01+m10)/s,0.25*s,(m12+m21)/s,(m02-m20)/s);}
        {double s=2*Math.Sqrt(1+m22-m00-m11);return new((m02+m20)/s,(m12+m21)/s,0.25*s,(m10-m01)/s);}
    }

    private GeometryResult EvaluateFilletWeld(FilletWeldRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var a=OcctGeometryBridge.ReadShape(recipe.Inputs[0],assets);using var b=OcctGeometryBridge.ReadShape(recipe.Inputs[1],assets);
        var beads=FilletWeldBeads(a,b,recipe.Leg,out double run,out bool allAround,out int skipped,token);
        try
        {
            if(beads.Count==0)throw CadMessage.Failure("Kernel.BodiesNoWeldableEdge","The bodies do not meet along a straight or circular edge with an open corner to weld.");
            var result=beads[0].Clone();
            try
            {
                foreach(var bead in beads.Skip(1)){var fused=result.Fuse(bead);result.Dispose();result=fused;}
                using var stored=OcctGeometryBridge.StoreShape(result,assets);
                if(stored.Geometry.Kind is not (BodyKind.Solid or BodyKind.Compound))throw CadMessage.Failure("Kernel.WeldBeadNotSolid","The weld bead is not solid.");
                var symbol=recipe.Symbol(allAround);
                return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                    [new("WELD.FILLET",string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"Fillet weld {symbol}: {beads.Count} runs, {run:0.###} mm long{(skipped>0?$"; {skipped} free-form contact edges are not welded":"")}.")),
                     new("WELD.SYMBOL",symbol),
                     new("HISTORY.UNSUPPORTED","Weld topology history is not composed; reselect final topology explicitly.")]);
            }
            finally{result.Dispose();}
        }
        finally{foreach(var bead in beads)bead.Dispose();}
    }

    /// <summary>
    /// For every pair of coplanar, opposed planar faces (one per body) the contact region is their common face. Along each straight
    /// edge of that region where one body’s face continues and the other body rises from it, a triangular bead with legs on both faces
    /// is laid in the open corner. An edge where both bodies end flush has no corner and is not welded.
    /// </summary>
    internal static List<Shape> FilletWeldBeads(Shape a,Shape b,double leg,out double run,out bool allAround,out int skipped,CancellationToken token)
    {
        run=0;skipped=0;int boundary=0;
        var beads=new List<Shape>();
        using var adjacencyA=a.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        using var adjacencyB=b.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var planesA=Planes(adjacencyA);var planesB=Planes(adjacencyB);
        double tolerance=Math.Max(1e-7,leg*1e-6);
        try
        {
            foreach(var (fa,pa,na) in planesA)
            foreach(var (fb,pb,nb) in planesB)
            {
                token.ThrowIfCancellationRequested();
                if(na.Dot(nb)>-1+1e-9||Math.Abs((pb-pa).Dot(na))>tolerance)continue;
                using var common=adjacencyA.Ancestors[fa].Common(adjacencyB.Ancestors[fb]);
                if(FaceArea(common)<=1e-9)continue;
                var edges=common.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
                try
                {
                    foreach(var edge in edges)
                    {
                        boundary++;
                        using var native=global::OCCT.TopoDSFunctions.Edge(edge);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(native);
                        var type=curve.GetType();
                        bool circular=type==global::OCCT.GeomAbs_CurveType.GeomAbs_Circle;
                        if(type!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line&&!circular){skipped++;continue;}
                        Vector3d p1,p2,mid,along;double first=curve.FirstParameter(),last=curve.LastParameter();
                        using(var s=curve.Value(first))p1=V(s);
                        using(var e=curve.Value(last))p2=V(e);
                        if(circular)
                        {
                            var probe=edge.EvaluateEdge((first+last)/2);mid=V(probe.Point);
                            var start=edge.EvaluateEdge(first);along=new Vector3d(start.Tangent.X,start.Tangent.Y,start.Tangent.Z).Normalized();
                        }
                        else{mid=(p1+p2)*0.5;along=(p2-p1).Normalized();}
                        int sideB=SideFace(adjacencyB,fb,mid,tolerance),sideA=SideFace(adjacencyA,fa,mid,tolerance);
                        // The bead sits on the face that continues past the edge, against the other body's side face.
                        (TopologyAdjacency Owner,int Face,Vector3d Contact)? corner=sideB>=0&&sideA<0?(adjacencyB,sideB,na):sideA>=0&&sideB<0?(adjacencyA,sideA,nb):null;
                        if(corner is not {} c)continue;
                        // The side face's outward normal where the bead starts (planar for straight runs, e.g. a tube wall for circular ones).
                        var sideFace=c.Owner.Ancestors[c.Face];Vector3d ns;
                        if(!circular){if(PlaneOf(sideFace) is not {} side)continue;ns=side.Normal;}
                        else
                        {
                            var hits=SurfaceModeling.ProjectPoint(sideFace,new ModelPoint(p1.X,p1.Y,p1.Z),false);if(hits.Count==0)continue;
                            if(SurfaceModeling.Evaluate(sideFace,hits.MinBy(h=>h.Distance).Uv).Normal is not {} n)continue;ns=V(n).Normalized();
                        }
                        var u=ns-c.Contact*ns.Dot(c.Contact);if(u.Length<=1e-9)continue;u=u.Normalized();
                        var w=along.Cross(ns);if(w.Dot(c.Contact)<0)w=w*-1;
                        if(w.Dot(c.Contact)<=1e-6)continue;
                        if(circular)
                        {
                            // A ring bead: the triangle at the edge start revolved about the circle axis through the edge's span.
                            using var circle=curve.Circle();using var axis=circle.Axis();
                            beads.Add(RingBead(p1,u*leg,w.Normalized()*leg,axis,last-first));
                            run+=circle.Radius()*(last-first);
                        }
                        else{beads.Add(Bead(p1,p2,u*leg,w.Normalized()*leg));run+=(p2-p1).Length;}
                    }
                }
                finally{foreach(var edge in edges)edge.Dispose();}
            }
            allAround=beads.Count>0&&beads.Count==boundary;
            return beads;
        }
        catch{foreach(var bead in beads)bead.Dispose();throw;}
    }

    private static List<(int Face,Vector3d Point,Vector3d Normal)> Planes(TopologyAdjacency adjacency)
    {
        var result=new List<(int,Vector3d,Vector3d)>();
        for(int f=0;f<adjacency.Ancestors.Count;f++)if(PlaneOf(adjacency.Ancestors[f]) is {} plane)result.Add((f,plane.Point,plane.Normal));
        return result;
    }

    private static (Vector3d Point,Vector3d Normal)? PlaneOf(Shape face)
    {
        if(face.GetFaceSurfaceSnapshot().SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return null;
        var center=SurfaceModeling.Evaluate(face,new(0.5,0.5),normalized:true);
        return center.Normal is {} n?(V(center.Point),V(n).Normalized()):null;
    }

    /// <summary>The face of the body that meets face <paramref name="face"/> along a boundary edge through <paramref name="point"/>, or −1.</summary>
    private static int SideFace(TopologyAdjacency adjacency,int face,Vector3d point,double tolerance)
    {
        using var vertexMaker=new global::OCCT.BRepBuilderAPI_MakeVertex(new global::OCCT.gp_Pnt(point.X,point.Y,point.Z));using var vertex=vertexMaker.Shape();
        for(int i=0;i<adjacency.Items.Count;i++)
        {
            var owners=adjacency.GetAncestorIndices(i);
            if(owners.Length!=2||owners.Span[0]!=face&&owners.Span[1]!=face)continue;
            using var query=new global::OCCT.BRepExtrema_DistShapeShape(vertex,adjacency.Items[i]);
            if(query.IsDone()&&query.NbSolution()>0&&query.Value()<=tolerance)return owners.Span[0]==face?owners.Span[1]:owners.Span[0];
        }
        return -1;
    }

    /// <summary>The triangle (p, p + u, p + w) revolved about <paramref name="axis"/> through <paramref name="angle"/> radians.</summary>
    private static Shape RingBead(Vector3d p,Vector3d u,Vector3d w,global::OCCT.gp_Ax1 axis,double angle)
    {
        using var triangle=Triangle(p,p+u,p+w);using var revol=new global::OCCT.BRepPrimAPI_MakeRevol(triangle,axis,angle);return revol.Shape();
    }

    /// <summary>A triangular prism: the triangle (p1, p1 + u, p1 + w) swept from p1 to p2.</summary>
    private static Shape Bead(Vector3d p1,Vector3d p2,Vector3d u,Vector3d w)
    {
        using var triangle=Triangle(p1,p1+u,p1+w);var along=p2-p1;
        using var direction=new global::OCCT.gp_Vec(along.X,along.Y,along.Z);using var prism=new global::OCCT.BRepPrimAPI_MakePrism(triangle,direction);
        return prism.Shape();
    }

    private static Shape Triangle(Vector3d a,Vector3d b,Vector3d c)
    {
        using var p=new global::OCCT.gp_Pnt(a.X,a.Y,a.Z);using var q=new global::OCCT.gp_Pnt(b.X,b.Y,b.Z);using var r=new global::OCCT.gp_Pnt(c.X,c.Y,c.Z);
        using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon(p,q,r,true);using var wire=polygon.Wire();
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
}
