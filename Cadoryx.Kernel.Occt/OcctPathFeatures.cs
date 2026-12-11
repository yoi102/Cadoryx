using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Sketches;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Kernel.Occt;

/// <summary>Curve-driven patterns and ribs: features made from a body and a path drawn in a sketch.</summary>
public sealed partial class OcctGeometryKernel
{
    /// <summary>Points and unit tangents (sketch coordinates) at equal distances along a path, sampled densely by arc length.</summary>
    private static (Point2d Point,Vector3d Tangent)[] PathStations(SweepPath path,int count)
    {
        const int Samples=256;
        var samples=new List<(Point2d P,Vector3d T,double S)>();double length=0;
        foreach(var curve in path.Curves.Select(DirectedCurve))
            for(int k=0;k<=Samples;k++)
            {
                var e=curve.Evaluate(k/(double)Samples);var p=new Point2d(e.Point.X,e.Point.Y);
                var t=new Vector3d(e.FirstDerivative.X,e.FirstDerivative.Y,0);
                if(samples.Count>0)length+=double.Hypot(p.X-samples[^1].P.X,p.Y-samples[^1].P.Y);
                samples.Add((p,t.Length>1e-12?t.Normalized():samples.Count>0?samples[^1].T:new Vector3d(1,0,0),length));
            }
        if(length<1e-7)throw CadMessage.Failure("Kernel.PatternCurveNoLength","The pattern curve has no length.");
        var first=samples[0].P;var last=samples[^1].P;
        bool closed=double.Hypot(first.X-last.X,first.Y-last.Y)<1e-7;
        // A closed curve spreads the copies all the way round; an open one puts the last copy at its end.
        double step=closed?length/count:length/(count-1);
        var stations=new (Point2d,Vector3d)[count];int j=1;
        for(int i=0;i<count;i++)
        {
            double target=Math.Min(i*step,length);
            while(j<samples.Count-1&&samples[j].S<target)j++;
            var (a,b)=(samples[j-1],samples[j]);double span=b.S-a.S,u=span<1e-15?0:Math.Clamp((target-a.S)/span,0,1);
            var tangent=a.T*(1-u)+b.T*u;
            stations[i]=(new(a.P.X+(b.P.X-a.P.X)*u,a.P.Y+(b.P.Y-a.P.Y)*u),tangent.Length>1e-12?tangent.Normalized():a.T);
        }
        return stations;
    }

    /// <summary>The part transforms of the copies: each moves the curve start to its own point, turning with the curve when aligned.</summary>
    internal static RigidTransform3d[] CurvePatternTransforms(CurvePatternRecipe recipe)
    {
        var stations=PathStations(recipe.Path,recipe.Count);var plane=recipe.Path.Placement;var toSketch=plane.Inverse();
        var (start,startTangent)=stations[0];double startAngle=Math.Atan2(startTangent.Y,startTangent.X);
        return stations.Select(station=>
        {
            double angle=recipe.AlignToCurve?Math.Atan2(station.Tangent.Y,station.Tangent.X)-startAngle:0;
            var local=RigidTransform3d.Translate(station.Point.X,station.Point.Y,0)*
                new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,angle))*
                RigidTransform3d.Translate(-start.X,-start.Y,0);
            return plane*local*toSketch;
        }).ToArray();
    }

    private static Shape BuildCurvePattern(CurvePatternRecipe recipe,Shape source,CancellationToken token)
    {
        using(source)
        {
            var copies=new List<Shape>();
            try
            {
                foreach(var transform in CurvePatternTransforms(recipe))
                {
                    token.ThrowIfCancellationRequested();
                    using var native=OcctGeometryBridge.ToNative(transform);copies.Add(source.Transformed(native));
                }
                if(recipe.Fuse)
                {
                    var result=copies[0].Clone();
                    try
                    {
                        foreach(var copy in copies.Skip(1))
                        {token.ThrowIfCancellationRequested();var next=result.Fuse(copy);result.Dispose();result=next;}
                        return result;
                    }
                    catch{result.Dispose();throw;}
                }
                return Compound(copies);
            }
            finally{foreach(var copy in copies)copy.Dispose();}
        }
    }

    private static Shape Compound(IReadOnlyList<Shape> shapes)
    {
        using var value=new global::OCCT.TopoDS_Compound();using var builder=new global::OCCT.TopoDS_Builder();
        builder.MakeCompound(value);using var alias=new Shape(value);
        foreach(var shape in shapes)builder.Add(alias,shape);
        return new Shape(value);
    }

    /// <summary>
    /// The rib: the lines, extended both ways, bound a strip on the chosen side; thickened about the sketch plane, the strip is cut
    /// by the body and the piece next to the lines (closed off by the body) is united with it.
    /// </summary>
    private static Shape BuildRib(RibRecipe recipe,Shape source,CancellationToken token)
    {
        using(source)using(var rib=RibBody(recipe,source,token))return source.Fuse(rib);
    }
    /// <summary>A rib united with its body, the members of the body followed through the fuse; null when that cannot be proved.</summary>
    private static GeometryResult? EvaluateRib(RibRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var rib=RibBody(recipe,shape,token);
        using var map=TopologySnapshot.Create(shape);using var toolMap=TopologySnapshot.Create(rib);using var accepted=shape.Fuse(rib);
        var built=BooleanHistoryModeling.Build(TopologyBooleanOperation.Fuse,[map,toolMap]);
        return SameOffsetResult(built,accepted,token,true)?FinishTraced(recipe.Source,map,built,assets,token,[toolMap]):null;
    }
    /// <summary>Copies along a curve with the body they were copied from followed into the result: the first copy is the body itself.</summary>
    private static GeometryResult? EvaluateCurvePattern(CurvePatternRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);var maps=new List<TopologySnapshot>();
        try
        {
            var transforms=CurvePatternTransforms(recipe);
            if((transforms[0].Translation).Length>1e-12||transforms[0].Rotation!=Quaterniond.Identity||transforms.Length is <2 or >256)return null;
            maps.Add(TopologySnapshot.Create(shape));
            foreach(var transform in transforms.Skip(1))
            {token.ThrowIfCancellationRequested();using var native=OcctGeometryBridge.ToNative(transform);using var copy=shape.Transformed(native);maps.Add(TopologySnapshot.Create(copy));}
            using var accepted=Create(recipe,assets,token);
            var built=recipe.Fuse?BooleanHistoryModeling.Build(TopologyBooleanOperation.Fuse,maps):ShapeHistoryModeling.Compound(maps);
            return SameOffsetResult(built,accepted,token,true)?FinishTraced(recipe.Source,maps[0],built,assets,token,maps.Skip(1).ToArray()):null;
        }
        finally{foreach(var map in maps)map.Dispose();}
    }
    private static Shape RibBody(RibRecipe recipe,Shape source,CancellationToken token)
    {
        {
            var bounds=source.GetBoundingBox();
            double size=new Vector3d(bounds.Maximum.X-bounds.Minimum.X,bounds.Maximum.Y-bounds.Minimum.Y,bounds.Maximum.Z-bounds.Minimum.Z).Length;
            var points=recipe.Path.Curves.Select(c=>c.Start).Append(recipe.Path.Curves[^1].End).ToArray();
            double lines=recipe.Path.Curves.Sum(c=>double.Hypot(c.End.X-c.Start.X,c.End.Y-c.Start.Y));
            if(lines<1e-7)throw CadMessage.Failure("Kernel.RibLinesNoLength","The rib lines have no length.");
            double reach=10*(size+lines)+100;
            static Vector3d Direction(Point2d a,Point2d b)=>new Vector3d(b.X-a.X,b.Y-a.Y,0).Normalized();
            var firstDirection=Direction(points[0],points[1]);var lastDirection=Direction(points[^2],points[^1]);
            var chord=new Vector3d(points[^1].X-points[0].X,points[^1].Y-points[0].Y,0);
            if(chord.Length<1e-7)chord=firstDirection;chord=chord.Normalized();
            var side=new Vector3d(-chord.Y,chord.X,0)*(recipe.Flip?-1:1);
            Point2d Move(Point2d p,Vector3d d,double by)=>new(p.X+d.X*by,p.Y+d.Y*by);
            var before=Move(points[0],firstDirection,-reach);var after=Move(points[^1],lastDirection,reach);
            var outline=new List<Point2d>{before};outline.AddRange(points);
            outline.Add(after);outline.Add(Move(after,side,reach));outline.Add(Move(before,side,reach));

            double half=recipe.Thickness/2;var plane=recipe.Path.Placement;
            using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();
            foreach(var p in outline)
            {
                var world=plane.Apply(new(p.X,p.Y,-half));
                using var point=new global::OCCT.gp_Pnt(world.X,world.Y,world.Z);polygon.Add(point);
            }
            polygon.Close();using var wire=polygon.Wire();
            using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
            if(!faceMaker.IsDone())throw CadMessage.Failure("Kernel.RibLinesSelfCrossing","The rib lines cross themselves; draw them as one simple chain.");
            using var face=faceMaker.Face();
            var normal=plane.Rotation.Rotate(Vector3d.UnitZ)*recipe.Thickness;
            using var vector=new global::OCCT.gp_Vec(normal.X,normal.Y,normal.Z);
            using var strip=face.Extrude(vector);
            token.ThrowIfCancellationRequested();
            using var pieces=strip.Cut(source);
            // Just off the middle of the first line, on the material side, in the sketch plane.
            var a=points[0];var b=points[1];double nudge=Math.Max(1e-4,1e-3*double.Hypot(b.X-a.X,b.Y-a.Y));
            var probe=plane.Apply(new((a.X+b.X)/2+side.X*nudge,(a.Y+b.Y)/2+side.Y*nudge,0));
            using var at=new global::OCCT.gp_Pnt(probe.X,probe.Y,probe.Z);
            Shape? rib=null;
            var solids=pieces.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID).ToArray();
            int solidIndex=0;
            try
            {
                for(;solidIndex<solids.Length;solidIndex++)
                {
                    var solid=solids[solidIndex];
                    if(rib is null)
                    {
                        using var classifier=new global::OCCT.BRepClass3d_SolidClassifier(solid,at,1e-7);
                        if(classifier.State()==global::OCCT.TopAbs_State.TopAbs_IN){rib=solid;continue;}
                    }
                    solid.Dispose();
                }
                if(rib is null)throw CadMessage.Failure("Kernel.RibLinesMustRunOutsideBody","The rib lines must run outside the body, with the body on the rib's side; flip the side or move the lines.");
                var ribBounds=rib.GetBoundingBox();
                double extent=new Vector3d(ribBounds.Maximum.X-ribBounds.Minimum.X,ribBounds.Maximum.Y-ribBounds.Minimum.Y,ribBounds.Maximum.Z-ribBounds.Minimum.Z).Length;
                if(extent>2*(size+lines))throw CadMessage.Failure("Kernel.RibNotClosedByBody","The body does not close the rib off on that side; flip the side or extend the lines to the body.");
                var owned=rib;rib=null;return owned;
            }
            catch
            {
                for(int i=solidIndex+1;i<solids.Length;i++)solids[i]?.Dispose();
                rib?.Dispose();
                throw;
            }
        }
    }
}
