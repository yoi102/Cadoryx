using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>Freeform control-point editing of sheet faces and continuity analysis across shared edges.</summary>
public sealed partial class OcctGeometryKernel
{
    private static Shape Deform(Shape sheet,double distance,int pole,List<CadDiagnostic> diagnostics)
    {using var mapped=DeformMapped(sheet,distance,pole,diagnostics);return new Shape(mapped.Shape);}
    /// <summary>
    /// The one face is rebuilt from its moved control points with no native record, so by construction it is the new face; its edges and
    /// vertices are new and have no record.
    /// </summary>
    private static MappedShape DeformMapped(Shape sheet,double distance,int pole,List<CadDiagnostic> diagnostics)
    {
        if(Count(sheet,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=0)throw CadMessage.Failure("Kernel.DeformNeedsSheet","Deform edits an open sheet, not a solid.");
        var faces=sheet.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            if(faces.Length!=1)throw CadMessage.Failure("Kernel.DeformNeedsOneFace","Deform needs a sheet with exactly one face.");
            var face=faces[0];
            using(var native=global::OCCT.TopoDSFunctions.Face(face))
            {
                double u1=0,u2=0,v1=0,v2=0;global::OCCT.BRepTools.UVBounds(native,ref u1,ref u2,ref v1,ref v2);
                using var surface=global::OCCT.BRep_Tool.Surface(native);
                using var boxMaker=new global::OCCT.BRepBuilderAPI_MakeFace(surface,u1,u2,v1,v2,1e-7);using var box=boxMaker.Shape();
                if(Math.Abs(FaceArea(box)-FaceArea(face))>Math.Max(1e-9,FaceArea(box)*1e-6))
                    throw CadMessage.Failure("Kernel.DeformNeedsUntrimmedFace","Deform needs an untrimmed face; its trimming would be lost.");
            }
            var definition=DeformDefinition(face);
            var poles=definition.Poles.ToArray();
            if(pole>=poles.Length)throw CadMessage.Failure("Kernel.SurfaceControlPointIndexRange",$"The surface has {definition.UPoleCount}×{definition.VPoleCount} control points; choose 0 to {poles.Length-1}.",definition.UPoleCount,definition.VPoleCount,poles.Length-1);
            var p=poles[pole];
            var nearest=SurfaceModeling.ProjectPoint(face,p,false);
            if(nearest.Count==0)throw CadMessage.Failure("Kernel.ControlPointNotProjectable","The control point cannot be projected onto its surface.");
            var normal=SurfaceModeling.Evaluate(face,nearest.MinBy(s=>s.Distance).Uv).Normal??throw CadMessage.Failure("Kernel.SurfaceNoNormalThere","The surface has no normal there.");
            double length=Math.Sqrt(normal.X*normal.X+normal.Y*normal.Y+normal.Z*normal.Z);
            poles[pole]=new(p.X+normal.X/length*distance,p.Y+normal.Y/length*distance,p.Z+normal.Z/length*distance);
            var moved=definition.Kind==FreeformGeometryKind.Bezier?
                FreeformSurfaceDefinition.Bezier(definition.UPoleCount,definition.VPoleCount,poles,definition.Weights.Count==0?null:definition.Weights,definition.Bounds):
                FreeformSurfaceDefinition.BSpline(definition.UPoleCount,definition.VPoleCount,poles,definition.UKnots,definition.UMultiplicities,
                    definition.VKnots,definition.VMultiplicities,definition.UDegree,definition.VDegree,definition.UPeriodic,definition.VPeriodic,
                    definition.Weights.Count==0?null:definition.Weights,definition.Bounds);
            var result=FreeformAuthoring.CreateSurfaceFace(moved);
            int row=pole/definition.VPoleCount,column=pole%definition.VPoleCount;
            diagnostics.Add(new("SURFACE.DEFORM",FormattableString.Invariant(
                $"Moved control point ({row},{column}) of the {definition.UPoleCount}×{definition.VPoleCount} {definition.Kind} surface by {distance:0.###} mm along its normal.")));
            try{return Rebuilt([face],[result]).Map(result);}
            catch{result.Dispose();throw;}
        }
        finally{foreach(var face in faces)face.Dispose();}
    }

    /// <summary>
    /// The control points a deform moves: those of a Bézier or B-spline face, or of an analytic face (plane, cylinder, …) first written as exact
    /// NURBS.
    /// </summary>
    private static FreeformSurfaceDefinition DeformDefinition(Shape face)
    {
        Shape? converted=null;
        try
        {
            try{return FreeformAuthoring.GetSurfaceDefinition(face);}
            catch(ArgumentException)
            {
                using var nurbs=new global::OCCT.BRepBuilderAPI_NurbsConvert(face,true);converted=nurbs.Shape();
                using var convertedFaces=new DisposableShapes(converted.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE));
                if(convertedFaces.Items.Length!=1)throw CadMessage.Failure("Kernel.FaceNotConvertibleToBSpline","The face could not be converted to a B-spline.");
                return FreeformAuthoring.GetSurfaceDefinition(convertedFaces.Items[0]);
            }
        }
        finally{converted?.Dispose();}
    }

    private sealed class DisposableShapes(Shape[] items):IDisposable
    {
        public Shape[] Items {get;}=items;
        public void Dispose(){foreach(var item in Items)item.Dispose();}
    }

    /// <summary>
    /// Samples every edge shared by two faces: G0 is the gap between the faces, G1 the angle between their normals and G2 the jump in
    /// mean curvature. Each edge is classed G2, G1, G0 or open, and the body itself is returned unchanged.
    /// </summary>
    private static Shape AnalyzeContinuity(Shape body,List<CadDiagnostic> diagnostics,CancellationToken token)
    {
        using var adjacency=body.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        int g2=0,g1=0,g0=0,open=0,free=0;double maxGap=0,maxAngle=0,maxCurvature=0;
        for(int i=0;i<adjacency.Items.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            var owners=adjacency.GetAncestorIndices(i);
            using var edge=global::OCCT.TopoDSFunctions.Edge(adjacency.Items[i]);
            if(global::OCCT.BRep_Tool.Degenerated(edge))continue;
            if(owners.Length<2){free++;continue;}
            var a=adjacency.Ancestors[owners.Span[0]];var b=adjacency.Ancestors[owners.Span[1]];
            using(var fa=global::OCCT.TopoDSFunctions.Face(a))if(global::OCCT.BRep_Tool.IsClosed(edge,fa))continue;
            using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);
            double first=curve.FirstParameter(),last=curve.LastParameter(),gap=0,angle=0,curvature=0;
            for(int s=1;s<=7;s++)
            {
                using var point=curve.Value(first+(last-first)*s/8);var m=new ModelPoint(point.X(),point.Y(),point.Z());
                var pa=SurfaceModeling.ProjectPoint(a,m,false);var pb=SurfaceModeling.ProjectPoint(b,m,false);
                if(pa.Count==0||pb.Count==0)continue;
                var sa=pa.MinBy(x=>x.Distance);var sb=pb.MinBy(x=>x.Distance);
                var ea=SurfaceModeling.Evaluate(a,sa.Uv);var eb=SurfaceModeling.Evaluate(b,sb.Uv);
                gap=Math.Max(gap,Math.Sqrt(Math.Pow(sa.Point.X-sb.Point.X,2)+Math.Pow(sa.Point.Y-sb.Point.Y,2)+Math.Pow(sa.Point.Z-sb.Point.Z,2)));
                if(ea.Normal is {} na&&eb.Normal is {} nb)
                {
                    double dot=(na.X*nb.X+na.Y*nb.Y+na.Z*nb.Z)/Math.Sqrt((na.X*na.X+na.Y*na.Y+na.Z*na.Z)*(nb.X*nb.X+nb.Y*nb.Y+nb.Z*nb.Z));
                    angle=Math.Max(angle,Math.Acos(Math.Clamp(dot,-1,1))*180/Math.PI);
                }
                if(ea.MeanCurvature is {} ka&&eb.MeanCurvature is {} kb)curvature=Math.Max(curvature,Math.Abs(Math.Abs(ka)-Math.Abs(kb)));
            }
            maxGap=Math.Max(maxGap,gap);maxAngle=Math.Max(maxAngle,angle);maxCurvature=Math.Max(maxCurvature,curvature);
            if(gap>1e-4)open++;else if(angle>0.1)g0++;else if(curvature>1e-3)g1++;else g2++;
        }
        diagnostics.Add(new("SURFACE.CONTINUITY",FormattableString.Invariant(
            $"Shared edges: {g2} G2, {g1} G1, {g0} G0 only, {open} open; {free} free edges. Largest gap {maxGap:g3} mm, angle {maxAngle:0.###}°, curvature jump {maxCurvature:g3} 1/mm.")));
        return body.Clone();
    }
}
