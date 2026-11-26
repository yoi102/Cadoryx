using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    /// <summary>
    /// Moves one control point of a freeform face of a solid. Only inner control points of a face that uses its whole surface are moved, so every edge
    /// of the face stays exactly where it is and the neighbouring faces are not touched.
    /// </summary>
    private static GeometryResult MoveControlPoint(FaceOffsetRecipe recipe,Shape shape,TopologySnapshot map,IAssetStore assets,CancellationToken token)
    {
        var move=recipe.Move!;
        if(recipe.Faces.Length!=1)throw CadMessage.Failure("Kernel.ControlPointOneFace","A control point belongs to one face; pick only that face.");
        using var copier=new global::OCCT.BRepBuilderAPI_Copy(shape);using var copy=copier.Shape();
        // The same numbering as the topology snapshot, on a copy whose face can be replaced.
        using var members=new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();global::OCCT.TopExp.MapShapes(copy,members);int index=recipe.Faces[0].FullTopologyIndex;
        if(members.Extent()!=map.Topology.Count)throw CadMessage.Failure("Kernel.BodyCouldNotBeCopied","The body could not be copied.");
        using var source=members.FindKey(index+1);if(source.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)throw CadMessage.Failure("Kernel.PickedTopologyNotFace","The picked topology is not a face.");
        using var face=global::OCCT.TopoDSFunctions.Face(source);
        FreeformSurfaceDefinition definition;
        try{definition=FreeformAuthoring.GetSurfaceDefinition(source);}
        catch(ArgumentException){throw CadMessage.Failure("Kernel.OnlySplineFacesHavePoles","Only Bézier and B-spline faces have control points to move.");}
        if(definition.UPeriodic||definition.VPeriodic||definition.Kind!=FreeformGeometryKind.Bezier&&
            (definition.UMultiplicities[0]!=definition.UDegree+1||definition.UMultiplicities[^1]!=definition.UDegree+1||
             definition.VMultiplicities[0]!=definition.VDegree+1||definition.VMultiplicities[^1]!=definition.VDegree+1))
            throw CadMessage.Failure("Kernel.FaceClosesOnItself","The face closes on itself, so its edges would move with its control points.");
        int count=definition.UPoleCount*definition.VPoleCount;
        if(move.Pole>=count)throw CadMessage.Failure("Kernel.FaceControlPointIndexRange",$"The face has {definition.UPoleCount}×{definition.VPoleCount} control points; choose 0 to {count-1}.",definition.UPoleCount,definition.VPoleCount,count-1);
        int row=move.Pole/definition.VPoleCount,column=move.Pole%definition.VPoleCount;
        if(row==0||column==0||row==definition.UPoleCount-1||column==definition.VPoleCount-1)
            throw CadMessage.Failure("Kernel.ControlPointOnFaceBorder",$"Control point {move.Pole} lies on the border of the {definition.UPoleCount}×{definition.VPoleCount} face; moving it would move an edge of a neighbouring face.",move.Pole,definition.UPoleCount,definition.VPoleCount);
        using(var whole=FreeformAuthoring.CreateSurfaceFace(definition))
        {
            double u1=0,u2=0,v1=0,v2=0,a1=0,a2=0,b1=0,b2=0;global::OCCT.BRepTools.UVBounds(face,ref u1,ref u2,ref v1,ref v2);
            using(var surface=global::OCCT.BRep_Tool.Surface(face))using(var plain=surface.Share())plain.Bounds(ref a1,ref a2,ref b1,ref b2);
            double size=Math.Max(a2-a1,b2-b1);
            if(Math.Abs(u1-a1)+Math.Abs(u2-a2)+Math.Abs(v1-b1)+Math.Abs(v2-b2)>1e-7*size||Math.Abs(FaceArea(whole)-FaceArea(source))>Math.Max(1e-9,FaceArea(whole)*1e-7))
                throw CadMessage.Failure("Kernel.FaceIsTrimmed","The face is trimmed, so its edges would move with its control points.");
        }
        token.ThrowIfCancellationRequested();
        var poles=definition.Poles.ToArray();var p=poles[move.Pole];poles[move.Pole]=new(p.X+move.Vector.X,p.Y+move.Vector.Y,p.Z+move.Vector.Z);
        var moved=definition.Kind==FreeformGeometryKind.Bezier?
            FreeformSurfaceDefinition.Bezier(definition.UPoleCount,definition.VPoleCount,poles,definition.Weights.Count==0?null:definition.Weights,definition.Bounds):
            FreeformSurfaceDefinition.BSpline(definition.UPoleCount,definition.VPoleCount,poles,definition.UKnots,definition.UMultiplicities,
                definition.VKnots,definition.VMultiplicities,definition.UDegree,definition.VDegree,false,false,definition.Weights.Count==0?null:definition.Weights,definition.Bounds);
        using var builder=new global::OCCT.BRep_Builder();using var replacement=new global::OCCT.TopoDS_Face();
        using(var carrier=FreeformAuthoring.CreateSurfaceFace(moved))using(var carrierFace=global::OCCT.TopoDSFunctions.Face(carrier))using(var surface=global::OCCT.BRep_Tool.Surface(carrierFace))
            builder.MakeFace(replacement,surface,global::OCCT.BRep_Tool.Tolerance(face));
        // The face keeps its wires and edges; each edge gets the same parameter curve on the new surface, which has the same parameters.
        foreach(var part in source.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
        using(part)using(var edge=global::OCCT.TopoDSFunctions.Edge(part))
        {
            double first=0,last=0;using var curve=global::OCCT.BRep_Tool.CurveOnSurface(edge,face,ref first,ref last);
            if(curve.IsNull())throw CadMessage.Failure("Kernel.FaceEdgeNoParameterCurve","An edge of the face has no parameter curve.");
            double tolerance=global::OCCT.BRep_Tool.Tolerance(edge);
            if(global::OCCT.BRep_Tool.IsClosed(edge,face))
            {
                using var turned=edge.Reversed();using var other=global::OCCT.TopoDSFunctions.Edge(turned);using var second=global::OCCT.BRep_Tool.CurveOnSurface(other,face,ref first,ref last);
                bool forward=edge.Orientation()!=global::OCCT.TopAbs_Orientation.TopAbs_REVERSED;
                builder.UpdateEdge(edge,forward?curve:second,forward?second:curve,replacement,tolerance);
            }
            else builder.UpdateEdge(edge,curve,replacement,tolerance);
            // The edge forgets the surface that is no longer there.
            using var none=new global::OCCT.Handle_Geom2d_Curve();builder.UpdateEdge(edge,none,face,tolerance);
        }
        using(var forward=source.Oriented(global::OCCT.TopAbs_Orientation.TopAbs_FORWARD))using(var walk=new global::OCCT.TopoDS_Iterator(forward,true,true))
            for(;walk.More();walk.Next()){using var wire=walk.Value();builder.Add(replacement,wire);}
        replacement.Orientation(source.Orientation());builder.NaturalRestriction(replacement,global::OCCT.BRep_Tool.NaturalRestriction(face));
        using var reshape=global::OCCT.Handle_BRepTools_ReShape.Create();reshape.SetModeConsiderLocation(true);reshape.Replace(source,replacement);
        using var raw=reshape.Apply(copy);
        Shape result;
        try{result=CopyOffsetSolid(raw,token);}
        catch(Exception error) when(error is CadValidationException or InvalidOperationException){throw CadMessage.Failure("Kernel.MovedPoleInvalidBody","The moved control point makes the body invalid or cut itself. "+error.Message,error.Data[CadMessage.DataKey] as CadMessage??(object)error.Message);}
        using(result)
        {
            if(Count(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)!=Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)||Count(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)!=Count(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
                throw CadMessage.Failure("Kernel.MovedPoleChangesFaces","The moved control point changes the faces of the body.");
            var faces=result.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            try
            {
                if(!faces.Any(f=>Same(f,poles)))throw CadMessage.Failure("Kernel.FaceLacksMovedPole","The face does not carry the moved control point.");
            }
            finally{foreach(var f in faces)f.Dispose();}
            using var stored=OcctGeometryBridge.StoreShape(result,assets);
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                [new("FACE.POLE",FormattableString.Invariant($"Moved control point ({row},{column}) of the {definition.UPoleCount}×{definition.VPoleCount} face; its edges are unchanged.")),NoHistory]);
        }
    }
    private static bool Same(Shape face,ModelPoint[] poles)
    {
        FreeformSurfaceDefinition d;
        try{d=FreeformAuthoring.GetSurfaceDefinition(face);}catch(ArgumentException){return false;}
        return d.Poles.Count==poles.Length&&d.Poles.Zip(poles).All(x=>Math.Abs(x.First.X-x.Second.X)+Math.Abs(x.First.Y-x.Second.Y)+Math.Abs(x.First.Z-x.Second.Z)<=1e-9);
    }
}
