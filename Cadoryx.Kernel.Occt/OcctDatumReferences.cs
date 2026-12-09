using Cadoryx.NativeOcct;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// 2026-12-09 (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): model vertices, edges and faces for datums built from references, read from
/// the exact BRep of the feature revision that made the picked body, and the native answers on freeform or bounded model topology.
/// </summary>
public sealed partial class OcctGeometryKernel:IDatumReferenceResolver
{
    public Task<ExactDatumGeometry> ResolveDatumReferenceAsync(DocumentSnapshot document,OccurrencePath path,BodyId bodyId,int fullTopologyIndex,
        string fingerprint,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();
        var occurrence=document.EnumerateOccurrences().SingleOrDefault(o=>o.Path.Equals(path))??
            throw CadMessage.Failure("Kernel.AssemblyInstancePathGone","The selected instance path no longer exists.");
        if(document.Definitions[occurrence.DefinitionId] is not PartDefinition part||!part.Bodies.Contains(bodyId)||!document.Bodies.TryGetValue(bodyId,out var body))
            throw CadMessage.Failure("Kernel.AssemblyBodyNotInDefinition","The selected body is not in this instance definition.");
        if(body.Producer is not {} producer||!document.Features.TryGetValue(producer,out var feature)||feature.IsStale||feature.IsSuppressed||feature.Result!=body.Geometry)
            throw CadMessage.Failure("Kernel.DatumReferenceNeedsFeatureBody","Only a vertex, edge or face of a body made by a current feature can carry a datum (an imported body without its feature, or one out of date, cannot be followed).");
        using var hold=assets.Acquire(feature.Result.AssetId);
        using var shape=OcctGeometryBridge.ReadShape(feature.Result,assets);using var map=TopologySnapshot.Create(shape);
        if(map.Fingerprint!=fingerprint||fullTopologyIndex<0||fullTopologyIndex>=map.Topology.Count)
            throw CadMessage.Failure("Kernel.AssemblyBRepMapChanged","The picked BRep map changed; reselect the face or edge.");
        var kind=map.Topology[fullTopologyIndex].Kind switch
        {
            global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE=>HistoryShapeKind.Face,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE=>HistoryShapeKind.Edge,
            global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX=>HistoryShapeKind.Vertex,
            _=>throw CadMessage.Failure("Kernel.DatumReferenceNeedsVertexEdgeFace","Pick a vertex, an edge or a face.")
        };
        var selection=new ExactTopologySelection(document.Id,producer,feature.Result.Revision,feature.Result.AssetId,map.Fingerprint,fullTopologyIndex,kind,HistoryAdapterVersion);
        return ExtractReference(selection,feature.Result,map,token);
    },token);

    private static ExactDatumGeometry ExtractReference(ExactTopologySelection selection,GeometryAssetRef source,TopologySnapshot map,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();selection.ValidateReference();source.Validate();
        if(selection.Asset!=source.AssetId||selection.Revision!=source.Revision||!IsTopologySelectionAdapter(selection.AdapterVersion))
            throw CadMessage.Failure("Kernel.DatumSelectionAssetMismatch","Datum selection and asset identity differ or the adapter is unsupported.");
        var expected=selection.Kind switch{HistoryShapeKind.Face=>global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,HistoryShapeKind.Edge=>global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,_=>global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX};
        if(map.Fingerprint!=selection.Fingerprint||selection.FullTopologyIndex>=map.Topology.Count||map.Topology[selection.FullTopologyIndex].Kind!=expected)
            throw CadMessage.Failure("Kernel.DatumSelectionBRepChanged","Exact datum selection no longer matches its original BRep.");
        using var sub=map.CopySubshape(map.Select(selection.FullTopologyIndex));
        ExactDatumGeometry result;
        if(selection.Kind==HistoryShapeKind.Vertex)
            result=new ExactDatumGeometry(selection,source,ExactDatumKind.Vertex,P(sub.GetVertexPoint()),Vector3d.UnitZ){Reference=true};
        else if(selection.Kind==HistoryShapeKind.Edge)
        {
            var curve=sub.GetEdgeCurveSnapshot();double span=curve.LastParameter-curve.FirstParameter;
            if(!double.IsFinite(span)||span<=1e-12)throw CadMessage.Failure("Kernel.DatumEdgeDegenerate","The picked edge is degenerate.");
            if(curve.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line)
            {
                var a=P(sub.EvaluateEdge(curve.FirstParameter).Point);var b=P(sub.EvaluateEdge(curve.LastParameter).Point);var length=(b-a).Length;
                if(length<=1e-7)throw CadMessage.Failure("Kernel.DatumEdgeDegenerate","The picked edge is degenerate.");
                result=new ExactDatumGeometry(selection,source,ExactDatumKind.Line,a,(b-a)/length){Reference=true,Length=length};
            }
            else if(curve.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Circle&&span>=1e-6&&span<=Math.Tau+1e-9)
            {
                var (center,axis,radius)=Circle(P(sub.EvaluateEdge(curve.FirstParameter+span*.2).Point),P(sub.EvaluateEdge(curve.FirstParameter+span*.5).Point),
                    P(sub.EvaluateEdge(curve.FirstParameter+span*.8).Point));
                result=new ExactDatumGeometry(selection,source,ExactDatumKind.Circle,center,axis,radius)
                    {Reference=true,Start=P(sub.EvaluateEdge(curve.FirstParameter).Point),Angle=Math.Min(span,Math.Tau),Length=radius*Math.Min(span,Math.Tau)};
            }
            else
            {
                double mid=curve.FirstParameter+span/2;var at=sub.EvaluateEdge(mid);
                result=new ExactDatumGeometry(selection,source,ExactDatumKind.Curve,P(at.Point),P(at.Tangent).Normalized()){Reference=true,Length=sub.GetEdgeLength()};
            }
        }
        else
        {
            var surface=sub.GetFaceSurfaceSnapshot();double u=Mid(surface.FirstUParameter,surface.LastUParameter),v=Mid(surface.FirstVParameter,surface.LastVParameter);
            if(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            {var at=sub.EvaluateFace(u,v);result=new ExactDatumGeometry(selection,source,ExactDatumKind.Plane,P(at.Point),P(at.Normal).Normalized()){Reference=true};}
            else if(surface.SurfaceType is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)
            {
                double uspan=surface.LastUParameter-surface.FirstUParameter,vspan=surface.LastVParameter-surface.FirstVParameter;
                if(uspan<0.1||vspan<1e-7)throw CadMessage.Failure("Kernel.DatumSurfaceDegenerateDomain","Analytic surface has a degenerate angular or axial domain.");
                (Vector3d Center,Vector3d Axis,double Radius) Section(double at)=>Circle(
                    P(sub.EvaluateFace(surface.FirstUParameter+uspan*.2,at).Point),P(sub.EvaluateFace(surface.FirstUParameter+uspan*.5,at).Point),
                    P(sub.EvaluateFace(surface.FirstUParameter+uspan*.8,at).Point));
                var first=Section(surface.FirstVParameter+vspan*.25);var second=Section(surface.FirstVParameter+vspan*.75);double d=(second.Center-first.Center).Length;
                if(d<1e-7)throw CadMessage.Failure("Kernel.DatumSurfaceNoUniqueAxis","Analytic surface has no unique axial direction.");
                var direction=(second.Center-first.Center)/d;
                if(Math.Abs(Math.Abs(direction.Dot(first.Axis))-1)>1e-8||Math.Abs(Math.Abs(direction.Dot(second.Axis))-1)>1e-8)
                    throw CadMessage.Failure("Kernel.DatumCrossSectionsInconsistent","Analytic cross-sections are inconsistent with their native surface type.");
                if(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
                    result=new ExactDatumGeometry(selection,source,ExactDatumKind.Cylinder,first.Center,direction,first.Radius){Reference=true};
                else
                {
                    double angle=Math.Atan((second.Radius-first.Radius)/d);
                    if(Math.Abs(angle)<=1e-9)throw CadMessage.Failure("Kernel.DatumConeNoTaper","Conical face has no measurable taper.");
                    result=new ExactDatumGeometry(selection,source,ExactDatumKind.Cone,first.Center,direction,first.Radius){Reference=true,Angle=angle};
                }
            }
            else
            {var at=sub.EvaluateFace(u,v);result=new ExactDatumGeometry(selection,source,ExactDatumKind.Surface,P(at.Point),P(at.Normal).Normalized()){Reference=true};}
        }
        token.ThrowIfCancellationRequested();result.Validate();return result;
    }
    private static ExactDatumGeometry ExtractReference(ExactTopologySelection selection,GeometryAssetRef source,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(source,assets);using var map=TopologySnapshot.Create(shape);
        return ExtractReference(selection,source,map,token);
    }
    private static bool SameReference(ExactDatumGeometry a,ExactDatumGeometry b)=>a.Kind==b.Kind&&(a.Point-b.Point).Length<=1e-8&&(a.Direction-b.Direction).Length<=1e-10&&
        Math.Abs(a.Radius-b.Radius)<=1e-8&&(a.Start-b.Start).Length<=1e-8&&Math.Abs(a.Length-b.Length)<=1e-8&&Math.Abs(a.Angle-b.Angle)<=1e-10;

    public async Task<DatumNativeEvaluation> EvaluateDatumConstructionAsync(DatumConstruction construction,IAssetStore assets,CancellationToken token=default)
    {
        var holds=construction.References.Select(r=>r.Model?.Source.AssetId).OfType<AssetId>().Distinct().Select(id=>assets.Acquire(id)).ToArray();
        try{return await Run(()=>EvaluateNative(construction,assets,token),token).ConfigureAwait(false);}
        finally{foreach(var hold in holds)hold.Dispose();}
    }
    public async Task ConfirmDatumConstructionAsync(DatumConstruction construction,IAssetStore assets,CancellationToken token=default)
    {
        construction.Validate();if(!DatumReferences.NeedsNative(construction))return;
        var actual=await EvaluateDatumConstructionAsync(construction with{Native=null},assets,token).ConfigureAwait(false);
        var kept=construction.Native!;
        if((actual.Point-kept.Point).Length>1e-7||(actual.Direction-kept.Direction).Length>1e-9)
            throw CadMessage.Failure("Kernel.DatumConstructionStoredDiffers","A datum's stored position differs from the exact native geometry it is built on.");
    }
    private static DatumNativeEvaluation EvaluateNative(DatumConstruction c,IAssetStore assets,CancellationToken token)
    {
        if(!DatumReferences.NeedsNative(c))throw CadMessage.Failure("Kernel.DatumConstructionNotNative","This datum is worked out from its references without the kernel.");
        var shapes=new List<Shape>();
        try
        {
            Shape Sub(ExactDatumGeometry m)
            {
                var actual=ExtractReference(m.Selection,m.Source,assets,token);
                if(!SameReference(actual,m))throw CadMessage.Failure("Kernel.DatumStoredValuesDiffer","Stored analytic datum values differ from the exact native asset.");
                using var shape=OcctGeometryBridge.ReadShape(m.Source,assets);using var map=TopologySnapshot.Create(shape);
                var sub=map.CopySubshape(map.Select(m.Selection.FullTopologyIndex));shapes.Add(sub);return sub;
            }
            Vector3d PointOf(DatumGeometryRef r)=>r.Kind==DatumRefKind.Fixed?r.Fixed:r.Model is {Kind:ExactDatumKind.Vertex} v?v.Point:
                throw CadMessage.Failure("Kernel.DatumConstructionNeedsModelPoint","Pick a model vertex or a point on the model.");
            var refs=c.References;DatumNativeEvaluation result;
            switch(c.Kind)
            {
                case DatumConstructionKind.NormalToCurve:
                case DatumConstructionKind.OnCurve:
                {
                    var edge=Sub(refs[0].Model!);var curve=edge.GetEdgeCurveSnapshot();double first=curve.FirstParameter,last=curve.LastParameter;
                    double parameter;
                    if(c.Position==DatumCurvePosition.Point)parameter=Nearest(edge,PointOf(refs[1]),shapes);
                    else
                    {
                        double total=edge.GetEdgeLength();
                        double distance=c.Position switch{DatumCurvePosition.Start=>0,DatumCurvePosition.End=>total,DatumCurvePosition.DistanceFromStart=>c.Value,
                            DatumCurvePosition.DistanceFromEnd=>total-c.Value,_=>total*c.Value};
                        if(distance<-1e-9||distance>total+1e-9)throw new DatumSourceUnavailableException("Db.DatumPositionOffCurve","The distance along the curve is longer than the curve, or an axis has no end to measure from.");
                        parameter=AtLength(edge,first,last,Math.Clamp(distance,0,total),total);
                    }
                    var at=edge.EvaluateEdge(parameter);
                    result=new(c.Kind==DatumConstructionKind.NormalToCurve&&c.Position==DatumCurvePosition.Point?PointOf(refs[1]):P(at.Point),P(at.Tangent).Normalized());
                    break;
                }
                case DatumConstructionKind.FaceCenter:
                {
                    var face=Sub(refs[0].Model!);var properties=face.InspectAreaProperties();
                    result=new(P(properties.CenterOfMass),Vector3d.UnitZ);break;
                }
                case DatumConstructionKind.PointNormal:
                case DatumConstructionKind.Projection:
                {
                    var p=PointOf(refs[0]);var face=Sub(refs[1].Model!);var vertex=MakeDatumVertex(p);shapes.Add(vertex);
                    using var inspection=face.InspectDistanceTo(vertex);
                    var feet=inspection.Solutions.Where(s=>s.FirstFaceParameters is not null).ToArray();
                    if(feet.Length==0||feet.Select(s=>P(s.PointOnFirst)).Any(q=>(q-P(feet[0].PointOnFirst)).Length>1e-7))
                        throw CadMessage.Failure("Kernel.DatumProjectionNotUnique","The point has no single nearest point on that face (it lies on its axis or an equal distance from two places).");
                    var (u,v)=feet[0].FirstFaceParameters!.Value;var normal=P(face.EvaluateFace(u,v).Normal).Normalized();
                    result=new(c.Kind==DatumConstructionKind.Projection?P(feet[0].PointOnFirst):p,normal);break;
                }
                case DatumConstructionKind.Intersection:
                {
                    var edge=Sub(refs[0].Model!);var face=Sub(refs[1].Model!);
                    using var inspection=edge.InspectDistanceTo(face);
                    if(inspection.Solutions.Count==0||inspection.Distance>1e-6)throw CadMessage.Failure("Kernel.DatumEdgeMissesFace","The edge does not meet that face.");
                    var meets=inspection.Solutions.Select(s=>(Point:P(s.PointOnFirst),s.FirstEdgeParameter)).ToArray();
                    if(meets.Any(m=>(m.Point-meets[0].Point).Length>1e-6))throw CadMessage.Failure("Kernel.DatumEdgeMeetsFaceTwice","The edge meets that face in more than one point.");
                    double parameter=meets.FirstOrDefault(m=>m.FirstEdgeParameter is not null).FirstEdgeParameter??Nearest(edge,meets[0].Point,shapes);
                    result=new(meets[0].Point,P(edge.EvaluateEdge(parameter).Tangent).Normalized());break;
                }
                default:throw CadMessage.Failure("Kernel.DatumConstructionNotNative","This datum is worked out from its references without the kernel.");
            }
            token.ThrowIfCancellationRequested();result.Validate();return result;
        }
        finally{foreach(var shape in shapes)shape.Dispose();}
    }
    private static Shape MakeDatumVertex(Vector3d p)
    {
        using var point=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(point);return maker.Shape();
    }
    private static double Nearest(Shape edge,Vector3d p,List<Shape> shapes)
    {
        var vertex=MakeDatumVertex(p);shapes.Add(vertex);
        using var inspection=edge.InspectDistanceTo(vertex);
        var parameters=inspection.Solutions.Select(s=>s.FirstEdgeParameter).OfType<double>().ToArray();
        if(parameters.Length==0)
        {
            // The nearest place is an end of the edge.
            var curve=edge.GetEdgeCurveSnapshot();
            return (P(curve.StartPoint)-p).Length<=(P(curve.EndPoint)-p).Length?curve.FirstParameter:curve.LastParameter;
        }
        if(parameters.Any(u=>Math.Abs(u-parameters[0])>1e-9)&&inspection.Solutions.Select(s=>P(s.PointOnFirst)).Any(q=>(q-P(inspection.Solutions[0].PointOnFirst)).Length>1e-7))
            throw CadMessage.Failure("Kernel.DatumPointNotOnCurve","The point has no single nearest place on that edge.");
        return parameters[0];
    }
    /// <summary>The edge parameter at an arc length from its start (bisection on OCCT's exact arc length).</summary>
    private static double AtLength(Shape edge,double first,double last,double distance,double total)
    {
        if(distance<=0)return first;if(distance>=total)return last;
        using var e=global::OCCT.TopoDSFunctions.Edge(edge);using var concrete=global::OCCT.Handle_BRepAdaptor_Curve.Create(e);using var curve=concrete.AsAdaptor3d_Curve();
        double low=first,high=last;
        for(int i=0;i<200&&high-low>1e-14*Math.Max(1,Math.Abs(last-first));i++)
        {
            double mid=(low+high)/2;double length=global::OCCT.GCPnts_AbscissaPoint.Length(curve,first,mid);
            if(!double.IsFinite(length))throw CadMessage.Failure("Kernel.DatumEdgeLengthInvalid","OCCT returned an invalid edge length.");
            if(length<distance)low=mid;else high=mid;
        }
        return (low+high)/2;
    }
}
