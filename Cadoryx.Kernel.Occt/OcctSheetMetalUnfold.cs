using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Flat pattern of an existing (for example imported) sheet-metal solid: a uniform-thickness body whose skin consists of
/// planar faces joined by tangent cylindrical or conical bends. One skin is walked from a fixed planar face; every bend is replaced by
/// a strip of its allowance BA = θ(R + K·T) and the following face is rotated about the bend axis into the plane.
/// </summary>
public sealed partial class OcctGeometryKernel
{
    private enum UnfoldFaceKind { Plane, Cylinder, Cone, Other }
    private sealed record UnfoldFace(UnfoldFaceKind Kind,Vector3d Point,Vector3d Normal,double Area,Vector3d AxisPoint,Vector3d AxisDirection,double Radius,double HalfAngle=0);

    private static Vector3d V(ModelPoint p)=>new(p.X,p.Y,p.Z);
    private static Vector3d V(global::OCCT.gp_Pnt p)=>new(p.X(),p.Y(),p.Z());

    private static Shape Unfold(Shape body,double kFactor,int baseRank,List<CadDiagnostic> diagnostics,CancellationToken token,UnfoldDevelopment? development=null)
    {
        if(Count(body,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw CadMessage.Failure("Kernel.UnfoldNeedsOneSheetMetalSolid","Unfold needs one solid sheet-metal body.");
        using var adjacency=body.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        int count=adjacency.Ancestors.Count;
        if(count>4096)throw CadMessage.Failure("Kernel.UnfoldTooManyFaces","Unfold supports bodies of at most 4096 faces.");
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
            else if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)
            {
                // The axis point of a cone is its apex.
                using var cone=surface.Cone();using var axis=cone.Axis();using var apex=cone.Apex();using var direction=axis.Direction();
                faces[f]=new(UnfoldFaceKind.Cone,V(center.Point),normal,FaceArea(shape),V(apex),new Vector3d(direction.X(),direction.Y(),direction.Z()).Normalized(),0,Math.Abs(cone.SemiAngle()));
            }
            else faces[f]=new(UnfoldFaceKind.Other,V(center.Point),normal,FaceArea(shape),default,default,0);
        }
        var edgesOf=Enumerable.Range(0,count).Select(_=>new List<int>()).ToArray();
        for(int i=0;i<adjacency.Items.Count;i++)foreach(int f in adjacency.GetAncestorIndices(i).Span)edgesOf[f].Add(i);
        var planes=Enumerable.Range(0,count).Where(f=>faces[f].Kind==UnfoldFaceKind.Plane).OrderByDescending(f=>faces[f].Area).ThenBy(f=>f).ToArray();
        if(baseRank>=planes.Length)throw CadMessage.Failure("Kernel.UnfoldFixedFaceOutOfRange",$"The body has {planes.Length} planar faces; choose a fixed face from 0 to {Math.Max(0,planes.Length-1)}.",planes.Length,Math.Max(0,planes.Length-1));
        int fixedFace=planes[baseRank];
        var (thickness,opposite)=Thickness(adjacency,faces,fixedFace);
        double volume=body.InspectVolumeProperties().Mass;
        CadValidationException? failure=null;
        // A sharp (R = 0) bend breaks tangency on its inner skin, so the opposite skin is tried as well.
        foreach(int start in new[]{fixedFace,opposite})
        {
            try{return UnfoldSkin(body,adjacency,faces,edgesOf,start,thickness,kFactor,volume,diagnostics,token,development);}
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
        if(opposite<0)throw CadMessage.Failure("Kernel.UnfoldNoOppositeFace","No face lies opposite the fixed face, so the body has no sheet thickness.");
        return (best,opposite);
    }

    private static Shape UnfoldSkin(Shape body,TopologyAdjacency adjacency,UnfoldFace[] faces,List<int>[] edgesOf,int fixedFace,double t,double k,
        double volume,List<CadDiagnostic> diagnostics,CancellationToken token,UnfoldDevelopment? development=null)
    {
        var f0=faces[fixedFace];
        // 2026-12-10: a flat-pattern view also takes the blank face and the bend lines (see OcctSheetMetalFlatPattern.cs).
        if(development is not null){development.Bends.Clear();development.Thickness=t;}
        if(development is not null)development.Maps=new RigidTransform3d?[development.Marks.Count];
        // Flat space: the fixed face lies in z = 0 with its outward normal along +z, so the material is at z ∈ [−T, 0].
        var frame=new RigidTransform3d(f0.Point,NormalRotation(f0.Normal));var toFlat=frame.Inverse();
        var mapped=new Dictionary<int,RigidTransform3d>{[fixedFace]=toFlat};
        var usedBends=new HashSet<int>();var queue=new Queue<int>([fixedFace]);
        var flat=new List<Shape>();
        double planar=0,bendVolume=0,flatArea=0;int bends=0,cones=0;
        try
        {
            while(queue.Count>0)
            {
                token.ThrowIfCancellationRequested();
                int p=queue.Dequeue();var map=mapped[p];var plane=faces[p];
                using(var native=OcctGeometryBridge.ToNative(map))flat.Add(adjacency.Ancestors[p].Transformed(native));
                // 2026-12-10 (step 4): the centres of formed features on this face take its map (see OcctSheetMetalForms.cs).
                if(development is {Marks.Count:>0})LocateMarks(development,adjacency.Ancestors[p],plane.Point,plane.Normal,map,t);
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
                    if(faces[b].Kind is not (UnfoldFaceKind.Cylinder or UnfoldFaceKind.Cone)||usedBends.Contains(b)||!TangentLine(adjacency,e,plane,faces[b],out var a1,out var a2))continue;
                    // The bend's other tangent line leads to the next planar face.
                    int q=-1;Vector3d b1=default,b2=default;
                    foreach(int e2 in edgesOf[b])
                    {
                        if(e2==e)continue;
                        var o2=adjacency.GetAncestorIndices(e2);if(o2.Length!=2)continue;
                        int c=o2.Span[0]==b?o2.Span[1]:o2.Span[0];
                        if(c==p||faces[c].Kind!=UnfoldFaceKind.Plane||!TangentLine(adjacency,e2,faces[c],faces[b],out var c1,out var c2))continue;
                        if(q>=0&&q!=c)throw CadMessage.Failure("Kernel.BendJoinsMoreThanTwoFaces","A bend joins more than two planar faces.");
                        q=c;b1=c1;b2=c2;
                    }
                    if(q<0)throw CadMessage.Failure("Kernel.BendNotEndingOnTangentFace","A bend does not end on a tangent planar face.");
                    usedBends.Add(b);
                    var bend=faces[b];var next=faces[q];
                    if(bend.Kind==UnfoldFaceKind.Cone)
                    {
                        var opened=OpenCone(plane,bend,next,a1,a2,b1,b2,t,k);
                        if(development is not null)development.Bends.Add(ConeBendLine(opened,plane,bend,map,a1,a2,k));
                        using(var piece=ConeSector(opened.Apex,plane.Normal,a1,a2,opened.Turn))using(var place=OcctGeometryBridge.ToNative(map))flat.Add(piece.Transformed(place));
                        flatArea+=opened.Area;bendVolume+=opened.Volume;bends++;cones++;
                        if(!mapped.ContainsKey(q)){mapped[q]=map*opened.Unbend;queue.Enqueue(q);}
                        continue;
                    }
                    double angle=Math.Acos(Math.Clamp(plane.Normal.Dot(next.Normal),-1,1));
                    var radial=bend.Point-bend.AxisPoint;radial-=bend.AxisDirection*radial.Dot(bend.AxisDirection);
                    double inner=bend.Normal.Dot(radial)<0?bend.Radius:bend.Radius-t;
                    if(inner<-1e-7)throw CadMessage.Failure("Kernel.BendTighterThanThickness","A bend is tighter than the sheet thickness.");
                    inner=Math.Max(0,inner);
                    double allowance=angle*(inner+k*t),length=(a2-a1).Length;
                    // Direction in the face plane, across the tangent line, toward the bend.
                    var across=bend.Point-a1;across-=plane.Normal*across.Dot(plane.Normal);across-=bend.AxisDirection*across.Dot(bend.AxisDirection);
                    across=across.Normalized();
                    RigidTransform3d About(double turn)=>RigidTransform3d.Translate(bend.AxisPoint.X,bend.AxisPoint.Y,bend.AxisPoint.Z)*
                        new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(bend.AxisDirection,turn))*
                        RigidTransform3d.Translate(-bend.AxisPoint.X,-bend.AxisPoint.Y,-bend.AxisPoint.Z);
                    var unbend=new[]{About(angle),About(-angle)}.MaxBy(r=>r.Rotation.Rotate(next.Normal).Dot(plane.Normal));
                    if(unbend.Rotation.Rotate(next.Normal).Dot(plane.Normal)<1-1e-6)throw CadMessage.Failure("Kernel.BendFacesNotRotation","A bend’s faces are not related by a rotation about its axis.");
                    var strip=new[]{a1,a2,a2+across*allowance,a1+across*allowance}.Select(map.Apply).ToArray();
                    // 2026-12-10: the strip faces +z like the walls whichever way its tangent edge runs, so that the blank's faces unify into one.
                    if((strip[1]-strip[0]).Cross(strip[3]-strip[0]).Z<0)Array.Reverse(strip);
                    flat.Add(Quad(strip));flatArea+=allowance*length;
                    if(development is not null)
                    {
                        var lineStart=map.Apply(a1+across*(allowance/2));var lineEnd=map.Apply(a2+across*(allowance/2));
                        // Up when the bend curls toward the outside of the face it leaves (the side the blank is seen from).
                        development.Bends.Add(new(new(lineStart.X,lineStart.Y),new(lineEnd.X,lineEnd.Y),(bend.Point-a1).Dot(plane.Normal)>0?SheetMetalBendDirection.Up:SheetMetalBendDirection.Down,
                            angle*180/Math.PI,inner,inner,allowance,k));
                    }
                    bendVolume+=angle*length*((inner+t)*(inner+t)-inner*inner)/2;bends++;
                    if(!mapped.ContainsKey(q))
                    {
                        mapped[q]=map*RigidTransform3d.Translate(across.X*allowance,across.Y*allowance,across.Z*allowance)*unbend;queue.Enqueue(q);
                    }
                }
            }
            double expected=planar*t+bendVolume;
            if(Math.Abs(expected-volume)>Math.Max(1e-6,volume*1e-5))
                throw CadMessage.Failure("Kernel.UnfoldNotUniformSheet",$"The body is not a uniform {t:0.###} mm sheet of planar faces and cylindrical or conical bends seen from this face (volume {volume:0.###} vs {expected:0.###} mm³).",t,volume,expected);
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
                    throw CadMessage.Failure("Kernel.FlatPatternOverlaps",$"The flat pattern overlaps itself ({area:0.###} of {flatArea:0.###} mm²); add reliefs to the part.",area,flatArea);
                if(development is not null){development.Blank?.Dispose();development.Blank=blank.Clone();}
                using var direction=new global::OCCT.gp_Vec(0,0,-t);using var prism=new global::OCCT.BRepPrimAPI_MakePrism(blank,direction);using var solid=prism.Shape();
                if(Count(solid,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw CadMessage.Failure("Kernel.FlatPatternFallsApart","The flat pattern falls apart into several pieces.");
                using var back=OcctGeometryBridge.ToNative(frame);
                diagnostics.Add(new("SHEETMETAL.UNFOLD",$"Unfolded {bends} bends{(cones>0?$" ({cones} conical)":"")} of a {t:0.###} mm sheet with K = {k:0.###}: flat blank {flatArea:0.###} mm²."));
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
        if(bend.Kind==UnfoldFaceKind.Cone)
        {
            // A generator: it runs through the apex at the half angle, and the cone is tangent to the plane along it when their normals agree.
            var generator=(start-bend.AxisPoint).Length>(end-bend.AxisPoint).Length?start:end;var u=generator-bend.AxisPoint;
            if(u.Length<=1e-9)return false;u=u.Normalized();
            if((start-bend.AxisPoint).Cross(u).Length>1e-6||(end-bend.AxisPoint).Cross(u).Length>1e-6||Math.Abs(Math.Abs(u.Dot(bend.AxisDirection))-Math.Cos(bend.HalfAngle))>1e-7)return false;
            return ConeNormal(bend,generator).Dot(plane.Normal)>1-1e-6;
        }
        if(Math.Abs(along.Normalized().Dot(bend.AxisDirection))<1-1e-7)return false;
        // On the bend, the outward normal at the line is radial; it must match the plane's.
        var mid=(start+end)*0.5;var radial=mid-bend.AxisPoint;radial-=bend.AxisDirection*radial.Dot(bend.AxisDirection);
        if(radial.Length<=1e-9)return false;
        var bendNormal=radial.Normalized()*(bend.Normal.Dot(bend.Point-bend.AxisPoint-bend.AxisDirection*(bend.Point-bend.AxisPoint).Dot(bend.AxisDirection))>0?1:-1);
        return bendNormal.Dot(plane.Normal)>1-1e-6;
    }

    /// <summary>Unit normal of a cone at a point of it, on the side the face is seen from.</summary>
    private static Vector3d ConeNormal(UnfoldFace cone,Vector3d point)
    {
        Vector3d Away(Vector3d p)
        {
            var u=(p-cone.AxisPoint).Normalized();var side=u.Dot(cone.AxisDirection)>0?cone.AxisDirection:cone.AxisDirection*-1;
            var radial=(u-side*u.Dot(side)).Normalized();return (radial*Math.Cos(cone.HalfAngle)-side*Math.Sin(cone.HalfAngle)).Normalized();
        }
        return Away(point)*(cone.Normal.Dot(Away(cone.Point))>0?1:-1);
    }

    private readonly record struct OpenedCone(Vector3d Apex,double Turn,double Area,double Volume,RigidTransform3d Unbend,double Angle=0,double NearRadius=0,double FarRadius=0);

    /// <summary>
    /// A conical bend opened into the plane of <paramref name="plane"/>: the neutral cone has the same axis, so its apex lies on the tangent line, and
    /// its development is a sector about that apex. The bend must run between two generators and end square to them.
    /// </summary>
    private static OpenedCone OpenCone(UnfoldFace plane,UnfoldFace bend,UnfoldFace next,Vector3d a1,Vector3d a2,Vector3d b1,Vector3d b2,double t,double k)
    {
        double half=bend.HalfAngle,slope=Math.Tan(half),sine=Math.Sin(half),cosine=Math.Cos(half);
        double S(Vector3d p)=>(p-bend.AxisPoint).Length;
        double near=Math.Min(S(a1),S(a2)),far=Math.Max(S(a1),S(a2)),length=far-near;
        if(Math.Abs(Math.Min(S(b1),S(b2))-near)>1e-6||Math.Abs(Math.Max(S(b1),S(b2))-far)>1e-6)throw CadMessage.Failure("Kernel.ConicalBendNotSquare","A conical bend does not end square to its bend lines.");
        var outer=S(a1)>S(a2)?a1:a2;var outerB=S(b1)>S(b2)?b1:b2;var u=(outer-bend.AxisPoint).Normalized();var side=u.Dot(bend.AxisDirection)>0?bend.AxisDirection:bend.AxisDirection*-1;
        // Seen from inside, the skin is the inner one and the sheet lies outside of it.
        var radial=(u-side*u.Dot(side)).Normalized();bool inside=ConeNormal(bend,outer).Dot(radial)<0;
        double inner=inside?0:-t;if(near*slope+inner<-1e-7)throw CadMessage.Failure("Kernel.BendTighterThanThickness","A bend is tighter than the sheet thickness.");
        Vector3d Across(Vector3d n)=>(n-bend.AxisDirection*n.Dot(bend.AxisDirection)).Normalized();
        double angle=Math.Acos(Math.Clamp(Across(plane.Normal).Dot(Across(next.Normal)),-1,1));
        RigidTransform3d About(Vector3d point,Vector3d axis,double turn)=>RigidTransform3d.Translate(point.X,point.Y,point.Z)*
            new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(axis,turn))*RigidTransform3d.Translate(-point.X,-point.Y,-point.Z);
        var unbend=new[]{About(bend.AxisPoint,bend.AxisDirection,angle),About(bend.AxisPoint,bend.AxisDirection,-angle)}.MaxBy(r=>r.Rotation.Rotate(next.Normal).Dot(plane.Normal));
        if(unbend.Rotation.Rotate(next.Normal).Dot(plane.Normal)<1-1e-6||(unbend.Apply(outerB)-outer).Length>1e-5)
            throw CadMessage.Failure("Kernel.BendFacesNotRotation","A bend’s faces are not related by a rotation about its axis.");
        double shift=(inner+k*t)/slope;var apex=bend.AxisPoint-u*shift;double turn=angle*sine;
        // Toward the bend: the neutral sector lies on the side of the tangent line where the bend is.
        var across=bend.Point-a1;across-=plane.Normal*across.Dot(plane.Normal);across-=u*across.Dot(u);
        if(plane.Normal.Cross(u).Dot(across)<0)turn=-turn;
        double area=Math.Abs(turn)/2*((far+shift)*(far+shift)-(near+shift)*(near+shift));
        double volume=angle*cosine*((near+far)/2*slope+inner+t/2)*length*t;
        return new(apex,turn,area,volume,About(apex,plane.Normal,turn)*unbend,angle,near*slope+inner,far*slope+inner);
    }

    /// <summary>The planar sector swept by the segment a1–a2, which points at the apex, turning about the normal.</summary>
    private static Shape ConeSector(Vector3d apex,Vector3d normal,Vector3d a1,Vector3d a2,double turn)
    {
        var axis=normal*Math.Sign(turn);var spin=Quaterniond.FromAxisAngle(axis,Math.Abs(turn));
        Vector3d Turned(Vector3d p)=>apex+spin.Rotate(p-apex);var b1=Turned(a1);var b2=Turned(a2);
        Shape? Arc(Vector3d from,Vector3d to)=>(from-apex).Length<=1e-9?null:ArcEdge(apex,axis,from,to,(from-apex).Length);
        using var first=LineEdge(a1,a2);using var far=Arc(a2,b2);using var last=LineEdge(b2,b1);using var near=Arc(a1,b1);
        using var wires=new global::OCCT.BRepBuilderAPI_MakeWire();
        foreach(var edge in new[]{first,far,last,near}.OfType<Shape>()){using var native=global::OCCT.TopoDSFunctions.Edge(edge);wires.Add(native);}
        if(!wires.IsDone())throw CadMessage.Failure("Kernel.DevelopedConicalBendNotClosed","The developed conical bend is not closed.");
        using var wire=wires.Wire();using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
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
