using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Sketches;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>3D sketch paths (lines with tangent bend arcs, or interpolating splines) and pipes swept along wire bodies.</summary>
public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateSketch3D(Sketch3DRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        var authored=recipe;recipe=recipe.Solved(out var solution,token);(recipe with{Constraints=[]}).Validate();
        using var wire=Sketch3DWire(recipe,token);
        double length=wire.InspectProperties(MassPropertyKind.Length).Mass;
        if(recipe.Curve==Sketch3DCurve.Polyline&&Math.Abs(length-recipe.PolylineLength)>Math.Max(1e-6,length*1e-9))
            throw CadMessage.Failure("Kernel.Sketch3DWireLengthDiffers",$"The 3D sketch wire length {length:0.######} differs from its definition {recipe.PolylineLength:0.######}.",length,recipe.PolylineLength);
        using var stored=OcctGeometryBridge.StoreShape(wire,assets);
        if(stored.Geometry.Kind!=BodyKind.Wire)throw CadMessage.Failure("Kernel.Sketch3DNoWire","The 3D sketch did not produce a wire.");
        int edges=Count(wire,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("SKETCH3D.PATH",FormattableString.Invariant($"{edges} edges, length {length:0.###} mm{(recipe.Closed?", closed":"")}{(recipe.BendRadius>0?$", {recipe.Bends().Length} bends of R {recipe.BendRadius:0.###}":"")}.")),
             ..(authored.Constraints.IsEmpty?Array.Empty<CadDiagnostic>():[new("SKETCH3D.CONSTRAINTS",FormattableString.Invariant(
                 $"{authored.Constraints.Length} constraints solved in {solution.Iterations} steps (error {solution.Residual:g2}); {solution.FreeDegrees} degrees of freedom remain{(solution.FreeDegrees==0?" (fully constrained)":"")}."))]),
             new("HISTORY.UNSUPPORTED","3D sketch topology history is not composed; reselect final topology explicitly.")]);
    }

    internal static Shape Sketch3DWire(Sketch3DRecipe recipe,CancellationToken token)
    {
        var edges=new List<Shape>();
        try
        {
            if(recipe.Curve==Sketch3DCurve.Spline)
                edges.Add(SplineEdge(recipe));
            else
            {
                var points=recipe.Points;int n=points.Length,segments=recipe.Closed?n:n-1;
                var bends=recipe.Bends().ToDictionary(b=>b.Vertex);
                Vector3d Direction(int segment)=>(points[(segment+1)%n]-points[segment]).Normalized();
                for(int i=0;i<segments;i++)
                {
                    token.ThrowIfCancellationRequested();
                    var d=Direction(i);int end=(i+1)%n;
                    var start=points[i]+d*(bends.TryGetValue(i,out var b0)?b0.Setback:0);
                    var stop=points[end]-d*(bends.TryGetValue(end,out var b1)?b1.Setback:0);
                    edges.Add(LineEdge(start,stop));
                    if(recipe.BendRadius>0&&bends.TryGetValue(end,out var bend)&&(recipe.Closed||end<n-1))
                    {
                        var next=Direction(end);
                        var across=next-d*next.Dot(d);across=across.Normalized();
                        var center=stop+across*recipe.BendRadius;
                        edges.Add(ArcEdge(center,d.Cross(next).Normalized(),stop,points[end]+next*bend.Setback,recipe.BendRadius));
                    }
                }
            }
            using var maker=new global::OCCT.BRepBuilderAPI_MakeWire();
            foreach(var edge in edges){using var native=global::OCCT.TopoDSFunctions.Edge(edge);maker.Add(native);}
            if(!maker.IsDone())throw CadMessage.Failure("Kernel.Sketch3DEdgesNotConnected","The 3D sketch edges do not form one connected path.");
            return maker.Wire();
        }
        finally{foreach(var edge in edges)edge.Dispose();}
    }

    /// <summary>The interpolating spline, leaving its ends along the constrained axes towards the neighbouring point.</summary>
    private static Shape SplineEdge(Sketch3DRecipe recipe)
    {
        var points=recipe.Points;int n=points.Length;
        Vector3d? Tangent(int at)
        {
            int index=recipe.Constraints.IsDefaultOrEmpty?-1:recipe.Constraints.FirstOrDefault(c=>c.TangentAxis>=0&&c.A==at,new(Sketch3DConstraintKind.Fix,0)).TangentAxis;
            if(index<0)return null;
            var chord=at==0?points[1]-points[0]:points[n-1]-points[n-2];
            double along=index switch{0=>chord.X,1=>chord.Y,_=>chord.Z};
            if(Math.Abs(along)<=1e-9*Math.Max(1,chord.Length))throw CadMessage.Failure("Kernel.EndTangentSquareToSpline",$"The end tangent at point {at+1} is square to the spline there, so its direction is not defined.",at+1);
            return new Vector3d(index==0?Math.Sign(along):0,index==1?Math.Sign(along):0,index==2?Math.Sign(along):0);
        }
        var first=Tangent(0);var last=Tangent(n-1);
        ModelPoint? P(Vector3d? v)=>v is {} t?new ModelPoint(t.X,t.Y,t.Z):null;
        var edge=FreeformAuthoring.InterpolateCurve([..points.Select(p=>new ModelPoint(p.X,p.Y,p.Z))],P(first),P(last),periodic:recipe.Closed);
        if(first is null&&last is null)return edge;
        try
        {
            using var native=global::OCCT.TopoDSFunctions.Edge(edge);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(native);
            void Check(Vector3d? wanted,double parameter)
            {
                if(wanted is not {} w)return;
                var t=edge.EvaluateEdge(parameter).Tangent;
                if(new Vector3d(t.X,t.Y,t.Z).Normalized().Dot(w)<1-1e-9)throw CadMessage.Failure("Kernel.SplineNotFollowingEndTangent","The spline does not follow its end tangent.");
            }
            Check(first,curve.FirstParameter());Check(last,curve.LastParameter());
            return edge;
        }
        catch{edge.Dispose();throw;}
    }

    private static Shape LineEdge(Vector3d a,Vector3d b)
    {
        using var p=new global::OCCT.gp_Pnt(a.X,a.Y,a.Z);using var q=new global::OCCT.gp_Pnt(b.X,b.Y,b.Z);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(p,q);return maker.Edge();
    }

    /// <summary>The arc of the circle (centre, axis, radius) from <paramref name="from"/> counter-clockwise about the axis to <paramref name="to"/>.</summary>
    private static Shape ArcEdge(Vector3d center,Vector3d axis,Vector3d from,Vector3d to,double radius)
    {
        var x=(from-center).Normalized();
        using var origin=new global::OCCT.gp_Pnt(center.X,center.Y,center.Z);using var normal=new global::OCCT.gp_Dir(axis.X,axis.Y,axis.Z);
        using var xDirection=new global::OCCT.gp_Dir(x.X,x.Y,x.Z);using var frame=new global::OCCT.gp_Ax2(origin,normal,xDirection);
        using var circle=new global::OCCT.gp_Circ(frame,radius);
        using var p=new global::OCCT.gp_Pnt(from.X,from.Y,from.Z);using var q=new global::OCCT.gp_Pnt(to.X,to.Y,to.Z);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(circle,p,q);return maker.Edge();
    }

    private GeometryResult EvaluatePipe(PipeRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var path=OcctGeometryBridge.ReadShape(recipe.Path,assets);
        var wires=path.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_WIRE);
        try
        {
            if(wires.Length!=1)throw CadMessage.Failure("Kernel.PipePathNotSingleWire","The pipe path must be a single wire.");
            var spine=wires[0];
            var (start,tangent)=PathStart(spine);
            // Sharp corners are joined with mitred (right-corner) transitions, which keep the section area: volume stays section × length.
            bool sharp=HasSharpCorner(spine);
            double length=spine.InspectProperties(MassPropertyKind.Length).Mass;
            Shape Rod(double diameter)
            {
                using var profile=CircleWire(start,tangent,diameter/2);
                using var result=FreeformAuthoring.CreatePipeShell(spine,[profile],makeSolid:true,transition:sharp?PipeTransition.RightCorner:PipeTransition.Transformed);
                return result.Shape.Clone();
            }
            token.ThrowIfCancellationRequested();
            var pipe=Rod(recipe.OuterDiameter);
            try
            {
                if(recipe.Wall>0)
                {
                    using var bore=Rod(recipe.OuterDiameter-2*recipe.Wall);var cut=pipe.Cut(bore);pipe.Dispose();pipe=cut;
                }
                double expected=recipe.SectionArea*length,actual=pipe.InspectVolumeProperties().Mass;
                // A swept section keeps its area along a G1 path, so the volume is section × path length (the sweep is approximated).
                if(Math.Abs(actual-expected)>expected*1e-4)
                    throw CadMessage.Failure("Kernel.PipeNotFollowingPath",$"The pipe does not follow its path cleanly ({actual:0.###} vs {expected:0.###} mm³); the path bends more tightly than the pipe radius.",actual,expected);
                using var stored=OcctGeometryBridge.StoreShape(pipe,assets);
                if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.PipeNotOneSolid","The pipe is not one solid.");
                return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                    [new("PIPE.SWEEP",FormattableString.Invariant($"Pipe Ø{recipe.OuterDiameter:0.###}{(recipe.Wall>0?$" × {recipe.Wall:0.###}":"")} along {length:0.###} mm.")),
                     new("HISTORY.UNSUPPORTED","Pipe topology history is not composed; reselect final topology explicitly.")]);
            }
            finally{pipe.Dispose();}
        }
        finally{foreach(var wire in wires)wire.Dispose();}
    }

    /// <summary>True when two edges of the wire meet at a vertex with different tangent directions.</summary>
    private static bool HasSharpCorner(Shape wire)
    {
        var edges=wire.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            var ends=edges.Select(e=>
            {
                using var native=global::OCCT.TopoDSFunctions.Edge(e);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(native);
                var a=e.EvaluateEdge(curve.FirstParameter());var b=e.EvaluateEdge(curve.LastParameter());
                return new[]{(P:new Vector3d(a.Point.X,a.Point.Y,a.Point.Z),T:new Vector3d(a.Tangent.X,a.Tangent.Y,a.Tangent.Z).Normalized()),
                    (P:new Vector3d(b.Point.X,b.Point.Y,b.Point.Z),T:new Vector3d(b.Tangent.X,b.Tangent.Y,b.Tangent.Z).Normalized())};
            }).ToArray();
            for(int i=0;i<ends.Length;i++)for(int j=i+1;j<ends.Length;j++)
            foreach(var x in ends[i])foreach(var y in ends[j])
                if((x.P-y.P).Length<=1e-6&&Math.Abs(x.T.Dot(y.T))<1-1e-6)return true;
            return false;
        }
        finally{foreach(var edge in edges)edge.Dispose();}
    }

    /// <summary>Start point and unit tangent of a wire: the free end of its first edge (any vertex of a closed wire).</summary>
    private static (Vector3d Point,Vector3d Tangent) PathStart(Shape wire)
    {
        var edges=wire.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            using var first=global::OCCT.TopoDSFunctions.Edge(edges[0]);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(first);
            double a=curve.FirstParameter(),b=curve.LastParameter();
            var head=edges[0].EvaluateEdge(a);var tail=edges[0].EvaluateEdge(b);
            Vector3d P(ModelPoint p)=>new(p.X,p.Y,p.Z);
            bool reversed=first.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED;
            if(edges.Length>1)
            {
                // The start is the end of the first edge that the second edge does not touch.
                using var vertex=MakeVertex(P(tail.Point));using var second=new global::OCCT.BRepExtrema_DistShapeShape(edges[1],vertex);
                reversed=!(second.IsDone()&&second.NbSolution()>0&&second.Value()<=1e-6);
            }
            return reversed?(P(tail.Point),P(tail.Tangent).Normalized()*-1):(P(head.Point),P(head.Tangent).Normalized());
        }
        finally{foreach(var edge in edges)edge.Dispose();}
    }

    private static Shape MakeVertex(Vector3d p)
    {
        using var point=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(point);return maker.Shape();
    }

    private static Shape CircleWire(Vector3d center,Vector3d normal,double radius)
    {
        using var origin=new global::OCCT.gp_Pnt(center.X,center.Y,center.Z);using var axis=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);
        using var frame=new global::OCCT.gp_Ax2(origin,axis);using var circle=new global::OCCT.gp_Circ(frame,radius);
        using var edgeMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(circle);using var edge=edgeMaker.Edge();
        using var wireMaker=new global::OCCT.BRepBuilderAPI_MakeWire(global::OCCT.TopoDSFunctions.Edge(edge));return wireMaker.Wire();
    }
}
