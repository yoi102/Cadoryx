using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Flat pattern of an existing (for example imported) sheet-metal solid: a uniform-thickness body whose skin consists of
/// planar faces joined by tangent cylindrical bends. One skin is walked from a fixed planar face; every bend is replaced by
/// a strip of its allowance BA = θ(R + K·T) and the following face is rotated about the bend axis into the plane.
/// </summary>
public sealed partial class OcctGeometryKernel
{
    private enum UnfoldFaceKind { Plane, Cylinder, Other }
    private sealed record UnfoldFace(UnfoldFaceKind Kind,Vector3d Point,Vector3d Normal,double Area,Vector3d AxisPoint,Vector3d AxisDirection,double Radius);

    private static Vector3d V(ModelPoint p)=>new(p.X,p.Y,p.Z);
    private static Vector3d V(global::OCCT.gp_Pnt p)=>new(p.X(),p.Y(),p.Z());

    private static Shape Unfold(Shape body,double kFactor,int baseRank,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        if(Count(body,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw new CadValidationException("Unfold needs one solid sheet-metal body.");
        using var adjacency=body.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        int count=adjacency.Ancestors.Count;
        if(count>4096)throw new CadValidationException("Unfold supports bodies of at most 4096 faces.");
        var faces=new UnfoldFace[count];
        for(int f=0;f<count;f++)
        {
            token.ThrowIfCancellationRequested();
            var shape=adjacency.Ancestors[f];
            using var face=global::OCCT.TopoDSFunctions.Face(shape);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);
            var type=surface.GetType();
            var center=SurfaceModeling.Evaluate(shape,new(0.5,0.5),normalized:true);
            var normal=center.Normal is {} n?V(n).Normalized():Vector3d.Zero;
            if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
                faces[f]=new(UnfoldFaceKind.Plane,V(center.Point),normal,FaceArea(shape),default,default,0);
            else if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
            {
                using var cylinder=surface.Cylinder();using var axis=cylinder.Axis();using var location=axis.Location();using var direction=axis.Direction();
                faces[f]=new(UnfoldFaceKind.Cylinder,V(center.Point),normal,FaceArea(shape),V(location),new Vector3d(direction.X(),direction.Y(),direction.Z()).Normalized(),cylinder.Radius());
            }
            else faces[f]=new(UnfoldFaceKind.Other,V(center.Point),normal,FaceArea(shape),default,default,0);
        }
        var edgesOf=Enumerable.Range(0,count).Select(_=>new List<int>()).ToArray();
        for(int i=0;i<adjacency.Items.Count;i++)foreach(int f in adjacency.GetAncestorIndices(i).Span)edgesOf[f].Add(i);
        var planes=Enumerable.Range(0,count).Where(f=>faces[f].Kind==UnfoldFaceKind.Plane).OrderByDescending(f=>faces[f].Area).ThenBy(f=>f).ToArray();
        if(baseRank>=planes.Length)throw new CadValidationException($"The body has {planes.Length} planar faces; choose a fixed face from 0 to {Math.Max(0,planes.Length-1)}.");
        int fixedFace=planes[baseRank];
        var (thickness,opposite)=Thickness(adjacency,faces,fixedFace);
        double volume=body.InspectVolumeProperties().Mass;
        CadValidationException? failure=null;
        // A sharp (R = 0) bend breaks tangency on its inner skin, so the opposite skin is tried as well.
        foreach(int start in new[]{fixedFace,opposite})
        {
            try{return UnfoldSkin(body,adjacency,faces,edgesOf,start,thickness,kFactor,volume,diagnostics,token);}
            catch(CadValidationException error){failure??=error;}
        }
        throw failure!;
    }

    /// <summary>Sheet thickness: the distance from the fixed face to the nearest antiparallel planar face that faces it.</summary>
    private static (double Thickness,int Opposite) Thickness(TopologyAdjacency adjacency,UnfoldFace[] faces,int fixedFace)
    {
        var f0=faces[fixedFace];double best=double.PositiveInfinity;int opposite=-1;
        for(int f=0;f<faces.Length;f++)
        {
            var c=faces[f];
            if(c.Kind!=UnfoldFaceKind.Plane||c.Normal.Dot(f0.Normal)>-1+1e-6)continue;
            double d=(f0.Point-c.Point).Dot(f0.Normal);
            if(d<=1e-6||d>=best)continue;
            using var query=new global::OCCT.BRepExtrema_DistShapeShape(adjacency.Ancestors[fixedFace],adjacency.Ancestors[f]);
            if(query.IsDone()&&query.NbSolution()>0&&Math.Abs(query.Value()-d)<=1e-6*Math.Max(1,d)){best=d;opposite=f;}
        }
        if(opposite<0)throw new CadValidationException("No face lies opposite the fixed face, so the body has no sheet thickness.");
        return (best,opposite);
    }

    private static Shape UnfoldSkin(Shape body,TopologyAdjacency adjacency,UnfoldFace[] faces,List<int>[] edgesOf,int fixedFace,double t,double k,
        double volume,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        var f0=faces[fixedFace];
        // Flat space: the fixed face lies in z = 0 with its outward normal along +z, so the material is at z ∈ [−T, 0].
        var frame=new RigidTransform3d(f0.Point,NormalRotation(f0.Normal));var toFlat=frame.Inverse();
        var mapped=new Dictionary<int,RigidTransform3d>{[fixedFace]=toFlat};
        var usedBends=new HashSet<int>();var queue=new Queue<int>([fixedFace]);
        var flat=new List<Shape>();
        double planar=0,bendVolume=0,flatArea=0;int bends=0;
        try
        {
            while(queue.Count>0)
            {
                token.ThrowIfCancellationRequested();
                int p=queue.Dequeue();var map=mapped[p];var plane=faces[p];
                using(var native=OcctGeometryBridge.ToNative(map))flat.Add(adjacency.Ancestors[p].Transformed(native));
                planar+=plane.Area;flatArea+=plane.Area;
                foreach(int e in edgesOf[p])
                {
                    var owners=adjacency.GetAncestorIndices(e);
                    if(owners.Length!=2)continue;
                    int b=owners.Span[0]==p?owners.Span[1]:owners.Span[0];
                    // A coplanar neighbour (a face split along a seam) continues the same flat region.
                    if(faces[b].Kind==UnfoldFaceKind.Plane&&!mapped.ContainsKey(b)&&faces[b].Normal.Dot(plane.Normal)>1-1e-9&&
                        Math.Abs((faces[b].Point-plane.Point).Dot(plane.Normal))<=1e-7)
                    {mapped[b]=map;queue.Enqueue(b);continue;}
                    if(faces[b].Kind!=UnfoldFaceKind.Cylinder||usedBends.Contains(b)||!TangentLine(adjacency,e,plane,faces[b],out var a1,out var a2))continue;
                    // The bend's other tangent line leads to the next planar face.
                    int q=-1;
                    foreach(int e2 in edgesOf[b])
                    {
                        if(e2==e)continue;
                        var o2=adjacency.GetAncestorIndices(e2);if(o2.Length!=2)continue;
                        int c=o2.Span[0]==b?o2.Span[1]:o2.Span[0];
                        if(c==p||faces[c].Kind!=UnfoldFaceKind.Plane||!TangentLine(adjacency,e2,faces[c],faces[b],out _,out _))continue;
                        if(q>=0&&q!=c)throw new CadValidationException("A bend joins more than two planar faces.");
                        q=c;
                    }
                    if(q<0)throw new CadValidationException("A cylindrical bend does not end on a tangent planar face.");
                    usedBends.Add(b);
                    var bend=faces[b];var next=faces[q];
                    double angle=Math.Acos(Math.Clamp(plane.Normal.Dot(next.Normal),-1,1));
                    var radial=bend.Point-bend.AxisPoint;radial-=bend.AxisDirection*radial.Dot(bend.AxisDirection);
                    double inner=bend.Normal.Dot(radial)<0?bend.Radius:bend.Radius-t;
                    if(inner<-1e-7)throw new CadValidationException("A bend is tighter than the sheet thickness.");
                    inner=Math.Max(0,inner);
                    double allowance=angle*(inner+k*t),length=(a2-a1).Length;
                    // Direction in the face plane, across the tangent line, toward the bend.
                    var across=bend.Point-a1;across-=plane.Normal*across.Dot(plane.Normal);across-=bend.AxisDirection*across.Dot(bend.AxisDirection);
                    across=across.Normalized();
                    RigidTransform3d About(double turn)=>RigidTransform3d.Translate(bend.AxisPoint.X,bend.AxisPoint.Y,bend.AxisPoint.Z)*
                        new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(bend.AxisDirection,turn))*
                        RigidTransform3d.Translate(-bend.AxisPoint.X,-bend.AxisPoint.Y,-bend.AxisPoint.Z);
                    var unbend=new[]{About(angle),About(-angle)}.MaxBy(r=>r.Rotation.Rotate(next.Normal).Dot(plane.Normal));
                    if(unbend.Rotation.Rotate(next.Normal).Dot(plane.Normal)<1-1e-6)throw new CadValidationException("A bend’s faces are not related by a rotation about its axis.");
                    var strip=new[]{a1,a2,a2+across*allowance,a1+across*allowance}.Select(map.Apply).ToArray();
                    flat.Add(Quad(strip));flatArea+=allowance*length;
                    bendVolume+=angle*length*((inner+t)*(inner+t)-inner*inner)/2;bends++;
                    if(!mapped.ContainsKey(q))
                    {
                        mapped[q]=map*RigidTransform3d.Translate(across.X*allowance,across.Y*allowance,across.Z*allowance)*unbend;queue.Enqueue(q);
                    }
                }
            }
            double expected=planar*t+bendVolume;
            if(Math.Abs(expected-volume)>Math.Max(1e-6,volume*1e-5))
                throw new CadValidationException($"The body is not a uniform {t:0.###} mm sheet of planar faces and cylindrical bends seen from this face (volume {volume:0.###} vs {expected:0.###} mm³).");
            token.ThrowIfCancellationRequested();
            var blank=flat[0].Clone();
            try
            {
                foreach(var piece in flat.Skip(1)){var fused=blank.Fuse(piece);blank.Dispose();blank=fused;}
                using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(blank,true,true))
                {
                    unify.Build();var unified=unify.Shape();
                    if(!unified.IsNull()){blank.Dispose();blank=unified;}else unified.Dispose();
                }
                double area=FaceArea(blank);
                if(Math.Abs(area-flatArea)>Math.Max(1e-6,flatArea*1e-7))
                    throw new CadValidationException($"The flat pattern overlaps itself ({area:0.###} of {flatArea:0.###} mm²); add reliefs to the part.");
                using var direction=new global::OCCT.gp_Vec(0,0,-t);using var prism=new global::OCCT.BRepPrimAPI_MakePrism(blank,direction);using var solid=prism.Shape();
                if(Count(solid,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw new CadValidationException("The flat pattern falls apart into several pieces.");
                using var back=OcctGeometryBridge.ToNative(frame);
                diagnostics.Add(new("SHEETMETAL.UNFOLD",$"Unfolded {bends} bends of a {t:0.###} mm sheet with K = {k:0.###}: flat blank {flatArea:0.###} mm²."));
                return solid.Transformed(back);
            }
            finally{blank.Dispose();}
        }
        finally{foreach(var piece in flat)piece.Dispose();}
    }

    /// <summary>True when edge <paramref name="edge"/> is a straight line along the bend axis at which the planar face and the bend
    /// share their outward normal (a tangent bend line); returns its end points.</summary>
    private static bool TangentLine(TopologyAdjacency adjacency,int edge,UnfoldFace plane,UnfoldFace bend,out Vector3d start,out Vector3d end)
    {
        start=end=default;
        using var native=global::OCCT.TopoDSFunctions.Edge(adjacency.Items[edge]);
        if(global::OCCT.BRep_Tool.Degenerated(native))return false;
        using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(native);
        if(curve.GetType()!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line)return false;
        using(var a=curve.Value(curve.FirstParameter()))start=V(a);
        using(var b=curve.Value(curve.LastParameter()))end=V(b);
        var along=end-start;if(along.Length<=1e-9)return false;
        if(Math.Abs(along.Normalized().Dot(bend.AxisDirection))<1-1e-7)return false;
        // On the bend, the outward normal at the line is radial; it must match the plane's.
        var mid=(start+end)*0.5;var radial=mid-bend.AxisPoint;radial-=bend.AxisDirection*radial.Dot(bend.AxisDirection);
        if(radial.Length<=1e-9)return false;
        var bendNormal=radial.Normalized()*(bend.Normal.Dot(bend.Point-bend.AxisPoint-bend.AxisDirection*(bend.Point-bend.AxisPoint).Dot(bend.AxisDirection))>0?1:-1);
        return bendNormal.Dot(plane.Normal)>1-1e-6;
    }

    private static Shape Quad(Vector3d[] corners)
    {
        var points=corners.Select(c=>new global::OCCT.gp_Pnt(c.X,c.Y,c.Z)).ToArray();
        try
        {
            using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon(points[0],points[1],points[2],points[3],true);using var wire=polygon.Wire();
            using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
        }
        finally{foreach(var p in points)p.Dispose();}
    }
}
